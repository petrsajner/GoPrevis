"""Convert a GoPrevis animated GLB to a self-contained Blender project.

Called by GoPrevis in a factory-startup Blender background process. Core glTF
meshes, skins, morphs and transforms use Blender's own importer.
"""
import copy
import json
import math
import re
import shutil
import struct
import sys
import tempfile
from pathlib import Path

import bpy


def read_glb(source):
    magic, version, length, json_size, kind = struct.unpack("<4sIII4s", source.read(20))
    if (magic, version, kind) != (b"glTF", 2, b"JSON"):
        raise ValueError("Expected a binary glTF 2 scene.")
    doc = json.loads(source.read(json_size))
    bin_size, kind = struct.unpack("<I4s", source.read(8))
    if kind != b"BIN\0" or length != source.tell() + bin_size:
        raise ValueError("Invalid glTF binary buffer.")
    return doc, source.tell(), bin_size


def prepare_import(doc, source, offset, size, target):
    # Blender versions differ in pointer support. Convert those properties
    # explicitly and let the importer handle TRS, armatures and skin weights.
    imported = copy.deepcopy(doc)
    strips = {"KHR_animation_pointer", "KHR_node_visibility"}
    for key in ("extensionsUsed", "extensionsRequired"):
        kept = [e for e in imported.get(key, []) if e not in strips]
        if kept:
            imported[key] = kept
        else:
            imported.pop(key, None)
    anims = []
    for animation in imported.get("animations", []):
        channels = [c for c in animation["channels"] if c["target"].get("path") in
                    ("rotation", "translation", "scale", "weights")]
        if not channels:
            continue
        used = sorted({c["sampler"] for c in channels})
        indices = {old: new for new, old in enumerate(used)}
        animation["samplers"] = [animation["samplers"][i] for i in used]
        for c in channels:
            c["sampler"] = indices[c["sampler"]]
        animation["channels"] = channels
        anims.append(animation)
    if anims:
        imported["animations"] = anims
    else:
        imported.pop("animations", None)
    for node in imported["nodes"]:
        node.get("extensions", {}).pop("KHR_node_visibility", None)
    for p in doc["extras"]["goprevis"].get("properties", []):
        match = re.fullmatch(r"/materials/(\d+)/pbrMetallicRoughness/baseColorFactor", p["pointer"])
        if match:
            mat = imported["materials"][int(match[1])]
            mat.setdefault("pbrMetallicRoughness", {})["baseColorFactor"] = [1, 1, 1, 1]
            mat["alphaMode"] = "BLEND"
    encoded = json.dumps(imported, ensure_ascii=False, separators=(",", ":")).encode()
    encoded += b" " * (-len(encoded) % 4)
    with target.open("wb") as out:
        out.write(struct.pack("<4sIII4s", b"glTF", 2, 28 + len(encoded) + size, len(encoded), b"JSON"))
        out.write(encoded)
        out.write(struct.pack("<I4s", size, b"BIN\0"))
        source.seek(offset)
        shutil.copyfileobj(source, out, 1024 * 1024)


def floats(doc, source, offset, index):
    accessor = doc["accessors"][index]
    view = doc["bufferViews"][accessor["bufferView"]]
    channels = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[accessor["type"]]
    if accessor["componentType"] != 5126 or view.get("byteStride", channels * 4) != channels * 4:
        raise ValueError("Unsupported sampled glTF property layout.")
    source.seek(offset + view.get("byteOffset", 0) + accessor.get("byteOffset", 0))
    return list(struct.iter_unpack("<" + "f" * channels, source.read(accessor["count"] * channels * 4)))


def action_curves(action):
    for layer in action.layers:
        for strip in layer.strips:
            for bag in strip.channelbags:
                yield from bag.fcurves


def shift_imported_keys(amount):
    # The glTF importer maps t=0 to frame zero. GoPrevis frame zero is frame
    # one on the delivered Blender timeline. Shift once per shared action.
    for action in bpy.data.actions:
        for curve in action_curves(action):
            points = curve.keyframe_points
            if not points:
                continue
            arrays = {}
            for field in ("co", "handle_left", "handle_right"):
                coords = [0.] * (2 * len(points))
                points.foreach_get(field, coords)
                coords[::2] = [x + amount for x in coords[::2]]
                arrays[field] = coords
            for field, coords in arrays.items():
                points.foreach_set(field, coords)
            curve.update()


def put_curve(owner, path, component, frames, values, interpolation):
    if len(frames) != len(values) or not values:
        raise ValueError(f"Empty or mismatched samples for {path}.")
    animation = owner.animation_data_create()
    if animation.action is None:
        animation.action = bpy.data.actions.new("Shot · " + owner.name)
    action = animation.action
    if animation.action_slot is None:
        animation.action_slot = action.slots.new(owner.id_type, owner.name)
    layer = action.layers[0] if action.layers else action.layers.new("Shot")
    strip = layer.strips[0] if layer.strips else layer.strips.new(type="KEYFRAME")
    bag = strip.channelbag(animation.action_slot, ensure=True)
    curve = bag.fcurves.find(path, index=component)
    if curve:
        bag.fcurves.remove(curve)
    curve = bag.fcurves.new(path, index=component)
    points = curve.keyframe_points
    points.add(len(frames))
    points.foreach_set("co", [v for f, y in zip(frames, values) for v in (f, float(y))])
    ipo = "CONSTANT" if interpolation == "STEP" else "LINEAR"
    points.foreach_set("interpolation", [bpy.types.Keyframe.bl_rna.properties["interpolation"].enum_items[ipo].value] * len(frames))
    curve.update()


def animated_socket(tree, target, alpha=False):
    if not target.is_linked:
        return target
    source = target.links[0].from_socket
    if alpha:
        multiply = tree.nodes.new("ShaderNodeMath")
        multiply.operation = "MULTIPLY"
        factor, texture = multiply.inputs[:2]
    else:
        multiply = tree.nodes.new("ShaderNodeMixRGB")
        multiply.blend_type = "MULTIPLY"
        multiply.inputs[0].default_value = 1
        factor, texture = multiply.inputs[1:3]
    multiply.label = "GoPrevis animated factor"
    multiply.location = (target.node.location.x - 180, target.node.location.y - (200 if alpha else 0))
    tree.links.new(source, texture)
    tree.links.new(multiply.outputs[0], target)
    return factor


def material_animation(mat, frames, values, interpolation):
    tree = mat.node_tree
    shader = next((n for n in tree.nodes if n.type == "BSDF_PRINCIPLED"), None) if tree else None
    if shader is not None:
        color_input, alpha_input = shader.inputs["Base Color"], shader.inputs["Alpha"]
    else:
        # Blender imports KHR_materials_unlit as an emission shader. Its alpha
        # is the factor of the outermost transparent mix at Material Output.
        emission = next((n for n in tree.nodes if n.type == "EMISSION"), None) if tree else None
        out = next((n for n in tree.nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output), None) if tree else None
        mix = out.inputs["Surface"].links[0].from_node if out and out.inputs["Surface"].is_linked else None
        if emission is None or mix is None or mix.type != "MIX_SHADER":
            raise ValueError("Cannot identify the imported color and alpha shader: " + mat.name)
        color_input, alpha_input = emission.inputs["Color"], mix.inputs["Fac"]
    rgb = animated_socket(tree, color_input)
    alpha = animated_socket(tree, alpha_input, alpha=True)
    rgb.default_value = (*values[0][:3], 1.0)
    alpha.default_value = values[0][3]
    for i in range(3):
        put_curve(tree, rgb.path_from_id("default_value"), i, frames, [v[i] for v in values], interpolation)
    put_curve(tree, alpha.path_from_id("default_value"), 0, frames, [v[3] for v in values], interpolation)


def apply_visibility(doc, meta, objects):
    # Visibility on a glTF parent affects its entire subtree. Blender's
    # hide_render/hide_viewport flags belong to each individual object.
    tracks = {}
    for i, node in enumerate(doc["nodes"]):
        flag = node.get("extensions", {}).get("KHR_node_visibility", {}).get("visible", True)
        if not flag:
            tracks[i] = {0: False}
    for item in meta.get("visibility", []):
        track = tracks.setdefault(item["node"], {})
        track.update(zip(item["frames"], item["values"]))
    if not tracks:
        return
    parents = {child: i for i,n in enumerate(doc["nodes"]) for child in n.get("children", [])}
    for node, obj in objects.items():
        local = []
        index = node
        while index is not None:
            if index in tracks:
                local.append(tracks[index])
            index = parents.get(index)
        if not local:
            continue
        state = [True] * len(local)
        frames, flags = [], []
        for frame in sorted({0}.union(*(track.keys() for track in local))):
            for i, track in enumerate(local):
                state[i] = track.get(frame, state[i])
            hidden = not all(state)
            if not flags or flags[-1] != hidden:
                frames.append(frame + 1)
                flags.append(hidden)
        for prop in ("hide_render", "hide_viewport"):
            setattr(obj, prop, flags[0])
            if len(flags) > 1:
                put_curve(obj, prop, 0, frames, flags, "STEP")


def configure_camera(data, aspect, yfov, optics):
    data.sensor_fit = "HORIZONTAL"
    sensor, dof, aperture, focus, shift_x, shift_y = optics[0]["state"]
    data.sensor_width = sensor
    data.shift_x, data.shift_y = shift_x, shift_y
    data.dof.use_dof = bool(dof)
    data.dof.aperture_fstop = aperture
    data.dof.focus_distance = focus
    frames = [o["frame"] for o in optics]
    if len(frames) > 1:
        put_curve(data, "sensor_width", 0, frames, [o["state"][0] for o in optics], "STEP")
        put_curve(data, "dof.use_dof", 0, frames, [o["state"][1] for o in optics], "STEP")
        put_curve(data, "dof.aperture_fstop", 0, frames, [o["state"][2] for o in optics], "STEP")
        put_curve(data, "dof.focus_distance", 0, frames, [o["state"][3] for o in optics], "STEP")
        put_curve(data, "shift_x", 0, frames, [o["state"][4] for o in optics], "STEP")
        put_curve(data, "shift_y", 0, frames, [o["state"][5] for o in optics], "STEP")
    data.lens_unit = "MILLIMETERS"
    data.lens = sensor / 2 / (aspect * math.tan(yfov / 2))


def optics_of(meta, camera):
    return meta.get("optics", {}).get(str(camera)) or [{"frame": 1, "state": [36, 0, 2.8, 5, 0, 0]}]


def configure(scene, doc, source, offset):
    meta = doc["extras"]["goprevis"]
    fps, width, height = meta["fps"], meta["width"], meta["height"]
    objects = {int(o["goprevisNode"]): o for o in scene.objects if "goprevisNode" in o}
    cameras, lights = {}, {}
    for index, node in enumerate(doc["nodes"]):
        obj = objects.get(index)
        if "camera" in node:
            if obj is None or obj.type != "CAMERA":
                raise RuntimeError(f"Cannot identify imported camera {node.get('name', index)}.")
            cameras[node["camera"]] = obj.data
            camera = doc["cameras"][node["camera"]]
            if camera["type"] == "perspective":
                configure_camera(obj.data, width / height, camera["perspective"]["yfov"], optics_of(meta, node["camera"]))
        light = node.get("extensions", {}).get("KHR_lights_punctual", {}).get("light")
        if light is not None and obj is not None and obj.type == "LIGHT":
            lights[light] = obj.data
            definition = doc["extensions"]["KHR_lights_punctual"]["lights"][light]
            if "range" in definition and obj.data.type != "SUN":
                obj.data.use_custom_distance = True
                obj.data.cutoff_distance = definition["range"]
    scene.camera = objects[meta["activeCameraNode"]]
    if scene.camera.type != "CAMERA":
        raise RuntimeError("The active shot camera was not imported.")

    scene.world = bpy.data.worlds.new("GoPrevis environment")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    env = meta.get("environment", {})
    bg.inputs["Color"].default_value = env.get("background", [.14,.15,.17,1])
    bg.inputs["Strength"].default_value = env.get("brightness", 1.)
    materials = {}
    for mat in bpy.data.materials:
        if "goprevisMaterial" in mat:
            materials.setdefault(int(mat["goprevisMaterial"]), []).append(mat)
    for item in meta.get("properties", []):
        ptr = item["pointer"]
        if "/KHR_node_visibility/" in ptr:
            continue
        frames = [1 + round(v[0] * fps, 3) for v in floats(doc,source,offset,item["timesAccessor"])]
        values = floats(doc,source,offset,item["valuesAccessor"])
        interp = item["interpolation"]
        parts = ptr.strip("/").split("/")
        if parts[0] == "cameras" and parts[2:] == ["perspective", "yfov"]:
            cam = cameras[int(parts[1])]
            lens = [cam.sensor_width / 2 / ((width / height) * math.tan(v[0] * .5)) for v in values]
            put_curve(cam, "lens", 0, frames, lens, interp)
        elif parts[0] == "materials" and parts[2:] == ["pbrMetallicRoughness","baseColorFactor"]:
            for mat in materials[int(parts[1])]:
                material_animation(mat, frames, values, interp)
        elif parts[:3] == ["extensions","KHR_lights_punctual","lights"]:
            light = lights[int(parts[3])]
            if parts[-1] == "intensity":
                # Import uses the glTF add-on's COMPAT units.
                factor = 1 if light.type == "SUN" else 4 * math.pi
                put_curve(light,"energy",0,frames,[v[0]*factor for v in values],interp)
            elif parts[-1] == "color":
                for i in range(3):
                    put_curve(light,"color",i,frames,[v[i] for v in values],interp)
            elif parts[-1] == "range" and light.type != "SUN":
                light.use_custom_distance = True
                put_curve(light,"cutoff_distance",0,frames,[v[0] for v in values],interp)
        elif parts[:3] == ["extras","goprevis","environment"]:
            socket=bg.inputs["Color" if parts[-1]=="background" else "Strength"]
            for i in range(len(values[0])):
                put_curve(scene.world.node_tree,socket.path_from_id("default_value"),i,frames,[v[i] for v in values],interp)
        else:
            raise ValueError("Unrecognized animated GoPrevis property: " + ptr)
    apply_visibility(doc, meta, objects)
    scene.frame_start = 1
    scene.frame_end = meta["frameCount"]
    scene.render.resolution_x, scene.render.resolution_y = width, height
    scene.render.resolution_percentage = 100
    scene.render.pixel_aspect_x = scene.render.pixel_aspect_y = 1.
    scene.frame_set(1)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                area.spaces.active.region_3d.view_perspective = "CAMERA"
                area.spaces.active.overlay.show_overlays = False
                area.spaces.active.shading.type = "MATERIAL"
                area.spaces.active.shading.use_scene_lights = True
                area.spaces.active.shading.color_type = "MATERIAL"
    bpy.ops.object.select_all(action="DESELECT")


def main():
    if bpy.app.version < (4,5,0):
        raise RuntimeError("Blender 4.5 LTS or newer is required for native GoPrevis .blend export.")
    source_name, destination = sys.argv[sys.argv.index("--") + 1:]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    with open(source_name,"rb") as source:
        doc, offset, size = read_glb(source)
        meta = doc["extras"]["goprevis"]
        if meta["version"] != 1 or meta["fps"] <= 0 or meta["frameCount"] < 1:
            raise ValueError("Unsupported GoPrevis animation metadata.")
        # Film rates such as 24000/1001 are a whole rate over a base.
        rate = max(1, round(meta["fps"]))
        scene.render.fps, scene.render.fps_base = rate, rate / meta["fps"]
        with tempfile.TemporaryDirectory(prefix="goprevis-blender-") as temp:
            prepared = Path(temp)/"Shot.glb"
            prepare_import(doc,source,offset,size,prepared)
            status=bpy.ops.import_scene.gltf(filepath=str(prepared),import_pack_images=True,
                                              export_import_convert_lighting_mode="COMPAT")
            if "FINISHED" not in status:
                raise RuntimeError("Blender's glTF importer did not finish.")
            shift_imported_keys(1)
            configure(scene,doc,source,offset)
            bpy.ops.file.pack_all()
            if any(i.source == "FILE" and i.has_data and not i.packed_file for i in bpy.data.images):
                raise RuntimeError("An imported image could not be packed into the Blender file.")
            bpy.context.preferences.filepaths.save_version = 0
            if "FINISHED" not in bpy.ops.wm.save_as_mainfile(filepath=str(destination),compress=False):
                raise RuntimeError("Blender failed to write the project.")
    print("GOPREVIS_BLEND_OK",scene.frame_end,scene.render.fps,scene.camera.name,flush=True)


if __name__ == "__main__":
    main()
