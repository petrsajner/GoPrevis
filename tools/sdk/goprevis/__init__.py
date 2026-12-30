"""Build previs sets in a running GoPrevis from Python.

    from goprevis import connect, cylinder, lathe

    editor = connect()
    with editor.build("Pavilion") as b:
        stone = b.material("Stone", "#f0d9b5")
        b.add("Terrace", cylinder(4.7, 0.7), stone, at=(0, -0.7, 0))
    print(b.result)
    editor.save("Pavilion.goprevis")

Metres, Y up, cameras look along -Z, angles in degrees. Every shape stands on Y = 0 around the Y axis.
Running the same script again updates the parts it made. What somebody changed by hand stays.
"""
from .build import Build, Material, Result
from .client import Editor, GoPrevisError, SceneChanged, connect, editors
from .mesh import Mesh, Place
from .shapes import (Shape, arc, around, box, circle, cylinder, dome, extrude, in_line, lathe, loft, oval, sphere, spline, stairs,
                     sweep, tube)

__version__ = "1.0"
__all__ = ["connect", "editors", "Editor", "Build", "Material", "Result", "GoPrevisError", "SceneChanged", "Mesh", "Place", "Shape",
           "arc", "around", "box", "circle", "cylinder", "dome", "extrude", "in_line", "lathe", "loft", "oval", "sphere", "spline",
           "stairs", "sweep", "tube"]
