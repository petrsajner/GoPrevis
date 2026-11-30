"""In background Blender, compare the open .blend to independently evaluated GoPrevis camera samples."""
import json
import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector


def z_up(values):
    x,y,z = values
    return Vector((x,-z,y))


def verify(source):
    expected = json.loads(Path(source).read_text(encoding="utf-8-sig"))
    scene = bpy.context.scene
    samples = expected["samples"]
    assert (scene.frame_start, scene.frame_end) == (1, len(samples))
    assert scene.render.fps == expected["fps"] and scene.render.fps_base == 1.
    assert (scene.render.resolution_x,scene.render.resolution_y) == (expected["width"],expected["height"])
    assert scene.camera and scene.camera.type == "CAMERA"
    images = [image for image in bpy.data.images if image.source == "FILE"]
    assert all(image.packed_file for image in images), "Unpacked texture in the saved Blender project"
    pos_error = axis_error = fov_error = 0.
    for sample in samples:
        scene.frame_set(sample["frame"] + 1)
        evaluated = scene.camera.evaluated_get(bpy.context.evaluated_depsgraph_get())
        pos_error=max(pos_error,(evaluated.matrix_world.translation-z_up(sample["position"])).length)
        forward=(evaluated.matrix_world.to_quaternion() @ Vector((0,0,-1))).normalized()
        axis_error=max(axis_error,(forward-z_up(sample["forward"])).length)
        hfov = math.degrees(2*math.atan(evaluated.data.sensor_width/(2*evaluated.data.lens)))
        fov_error=max(fov_error,abs(hfov-sample["hfov"]))
    assert pos_error < .001 and axis_error < .0001 and fov_error < .003,(pos_error,axis_error,fov_error)
    print("BLENDER_CAMERA_VERIFIED",json.dumps(dict(camera=scene.camera.name,frames=len(samples),
          packedImages=len(images),maxPositionErrorMetres=pos_error,maxDirectionError=axis_error,maxHFovErrorDegrees=fov_error)))


if __name__ == "__main__":
    verify(sys.argv[sys.argv.index("--") + 1])
