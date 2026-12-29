"""In background Blender, compare the lens of the open .blend with values and picture points calculated by GoPrevis."""
import json
from pathlib import Path
import sys

import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector


def verify(source):
    expected = json.loads(Path(source).read_text(encoding="utf-8-sig"))
    scene = bpy.context.scene
    fps = scene.render.fps / scene.render.fps_base
    assert abs(fps - expected["fps"]) < 1e-5, ("fps", fps, expected["fps"])
    width, height = scene.render.resolution_x, scene.render.resolution_y
    assert (width, height) == (expected["width"], expected["height"])
    value_error = pixel_error = 0.
    for sample in expected["samples"]:
        scene.frame_set(sample["frame"] + 1)
        camera = scene.camera.evaluated_get(bpy.context.evaluated_depsgraph_get())
        data = camera.data
        assert data.dof.use_dof == sample["depthOfField"], ("depth of field", sample["frame"])
        for name, found in dict(sensorWidth=data.sensor_width, focalLength=data.lens, shiftX=data.shift_x, shiftY=data.shift_y,
                                aperture=data.dof.aperture_fstop, focusDistance=data.dof.focus_distance).items():
            error = abs(found - sample[name]) / max(1., abs(sample[name]))
            assert error < 1e-3, (name, sample["frame"], found, sample[name])
            value_error = max(value_error, error)
        for point in sample["points"]:
            x, y, z = point["world"]
            seen = world_to_camera_view(scene, camera, Vector((x, -z, y)))
            pixel_error = max(pixel_error, abs(seen.x * width - point["pixel"][0]), abs((1 - seen.y) * height - point["pixel"][1]))
    assert pixel_error < .5, ("pixels", pixel_error)
    print("BLENDER_OPTICS_VERIFIED", json.dumps(dict(version=bpy.app.version_string, samples=len(expected["samples"]), fps=fps,
          maxValueError=value_error, maxPixelError=pixel_error)))


if __name__ == "__main__":
    verify(sys.argv[sys.argv.index("--") + 1])
