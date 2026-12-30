"""Shapes of the SDK without an editor: python -m unittest discover tests/sdk"""
import inspect
from math import pi
from pathlib import Path
import re
import sys
import unittest
import warnings

import numpy as np

sys.path[:0] = [str(Path(__file__).resolve().parents[2] / "tools/sdk"), str(Path(__file__).resolve().parents[2] / "examples/python")]

import goprevis  # noqa: E402
from goprevis import Mesh, arc, around, box, circle, cylinder, extrude, in_line, lathe, loft, oval, sphere, spline, stairs, sweep, tube  # noqa: E402
from goprevis.build import Build, _color, _slug  # noqa: E402
from goprevis.mesh import _places, join  # noqa: E402

SQUARE = [(-0.1, -0.1), (0.1, -0.1), (0.1, 0.1), (-0.1, 0.1)]
CORNER = [(0, 0), (2, 0), (2, 1), (1, 1), (1, 2), (0, 2)]


def volume(mesh):
    a, b, c = (mesh.vertices[mesh.triangles[:, i]] for i in range(3))
    return float(np.einsum("ij,ij->", a, np.cross(b, c))) / 6


class Shapes(unittest.TestCase):
    def solid(self, mesh, expected=None, tolerance=0.002):
        """Closed, facing outwards, without empty triangles."""
        self.assertEqual(mesh.problems(), [])
        self.assertEqual(len(mesh.clean().triangles), len(mesh.triangles))
        _, sides = np.unique(np.sort(_places(mesh.vertices)[mesh.triangles[:, [0, 1, 1, 2, 2, 0]].reshape(-1, 2)], 1), axis=0, return_counts=True)
        self.assertTrue((sides == 2).all(), "open or shared edges")
        self.assertGreater(volume(mesh), 0)
        if expected is not None:
            self.assertAlmostEqual(volume(mesh) / expected, 1, delta=tolerance)

    def raises(self, words, make):
        with self.assertRaises((ValueError, TypeError)) as caught:
            make()
        self.assertIn(words, str(caught.exception))

    def test_box(self):
        self.solid(box(2, 1, 0.5), 1)
        for bevel in (0.05, 0.25):
            mesh = box(2, 1, 0.5, bevel=bevel)
            self.solid(mesh)
            np.testing.assert_allclose(mesh.size, (2, 1, 0.5), atol=1e-9)
            self.assertAlmostEqual(mesh.vertices[:, 1].min(), 0)
        with warnings.catch_warnings(record=True) as told:
            warnings.simplefilter("always")
            self.solid(box(1, 0.5, 1, bevel=0.4))
        self.assertIn("half of the shortest side, so 0.25 is used", str(told[0].message))
        self.raises("height", lambda: box(1, 0, 1))

    def test_cylinder_and_sphere(self):
        self.solid(cylinder(1, 2, sides=256), 2 * pi)
        self.solid(cylinder(1, 2, top=0, sides=256), 2 * pi / 3)
        self.solid(cylinder(1, 2, bevel=0.2))
        self.solid(sphere(1, 192, 128), 4 / 3 * pi)
        self.raises("height", lambda: cylinder(1, -1))
        self.raises("radius", lambda: sphere(0))

    def test_stairs(self):
        mesh = stairs(4, 3, 0.17, 0.3)
        self.solid(mesh, 3 * 0.17 * 0.3 * 10)
        np.testing.assert_allclose((mesh.vertices.min(0), mesh.vertices.max(0)), ((-1.5, 0, -1.2), (1.5, 0.68, 0)), atol=1e-9)
        self.raises("steps", lambda: stairs(0, 1, 1, 1))

    def test_lathe(self):
        self.solid(lathe([(1, 0), (2, 0), (2, 1), (1, 1), (1, 0)], 256), 3 * pi)
        for profile, whole in (([(0, 0), (1, 0), (1, 1), (0, 1)], pi), ([(1, 0), (2, 0), (2, 1), (1, 1), (1, 0)], 3 * pi)):
            for points in (profile, profile[::-1]):
                for part in (90, -120):
                    self.solid(lathe(points, 128, part, 30), whole * abs(part) / 360)
        ribs = lathe([(0, 0), (1, 0), (1, 1), (0, 1)], ribs=24, rib_depth=0.05)
        self.solid(ribs)
        self.assertAlmostEqual(ribs.size[0], 2.1, places=3)
        open_wall = lathe([(1, 0), (1, 2)])
        self.assertEqual(open_wall.problems(), [])
        middle = open_wall.vertices[open_wall.triangles].mean(1)
        a, b, c = (open_wall.vertices[open_wall.triangles[:, i]] for i in range(3))
        self.assertTrue((np.einsum("ij,ij->i", np.cross(b - a, c - a), middle * (1, 0, 1)) > 0).all(), "going up faces outwards")
        self.raises("negative radius", lambda: lathe([(0, 0), (-1, 1)]))
        self.raises("two different", lambda: lathe([(1, 0), (1, 0)]))

    def test_extrude(self):
        for outline in (CORNER, CORNER[::-1]):
            self.solid(extrude(outline, 0.5), 1.5)
        self.raises("enclose", lambda: extrude([(0, 0), (1, 0), (2, 0)], 1))
        self.raises("crosses itself", lambda: extrude([(0, 0), (3, 2), (3, 0), (0, 2), (-1, 1)], 1))
        self.raises("depth", lambda: extrude(CORNER, 0))

    def test_sweep(self):
        self.solid(sweep(SQUARE, [(0, 0, 0), (0, 0, -3)]), 0.12)
        self.solid(sweep(SQUARE, [(0, 0, 0), (0, 0, -3), (3, 0, -3)]), 0.24)
        ring = sweep(SQUARE, circle(2, 1, 256))
        self.solid(ring, 0.04 * 4 * pi)
        self.assertAlmostEqual(ring.size[1], 0.2)
        rail = sweep([(-0.1, 0), (0.1, 0), (0.1, 0.05), (-0.1, 0.05)], [(np.sin(a), a, np.cos(a)) for a in np.linspace(0, 6, 80)])
        self.solid(rail)
        starts = rail.vertices[:4 * 5].reshape(4, 5, 3)
        self.assertAlmostEqual(starts[0, 0, 1], starts[0, 1, 1], msg="a climbing handrail stays level")
        self.solid(tube([(0, 0, 0), (0, 2, 0)], 0.1, 64), pi * 0.02)
        self.solid(tube(spline([(0, 0, 0), (1, 2, 0), (2, 0, 1), (0, 3, 3)]), 0.1))
        self.solid(tube(spline([(0, 0, 0), (1, 2, 0), (2, 0, 1), (0, 3, 3)], closed=True), 0.1))
        self.raises("two different points", lambda: sweep(SQUARE, [(0, 0, 0)]))

    def test_loft(self):
        for sections in ([oval(1, y=0, sides=256), oval(1, y=2, sides=256)], [oval(1, y=2, sides=256), oval(1, y=0, sides=256)]):
            self.solid(loft(sections), 2 * pi)
        self.solid(loft([oval(1, y=0, sides=32), oval(0.5, y=1, sides=48)]))

        def curtain(tie):
            return loft([oval(0.38, 0.3, 0, 12), oval(0.14, 0.12, tie, 12), oval(0.55, 0.5, 4.4, 12)], steps=8)
        low, high = curtain(1.2), curtain(1.6)
        self.solid(low)
        for y in (0, 4.4):
            np.testing.assert_allclose(low.vertices[np.isclose(low.vertices[:, 1], y)], high.vertices[np.isclose(high.vertices[:, 1], y)])
        waist = np.hypot(low.vertices[:, 0], low.vertices[:, 2])[(low.vertices[:, 1] > 0.1) & (low.vertices[:, 1] < 4.3)]
        self.assertGreaterEqual(waist.min(), 0.12 * 0.9 - 1e-6, "no bulge past the tie")
        self.raises("two sections", lambda: loft([oval(1)]))

    def test_curves(self):
        points = [(0, 0, 0), (1, 1, 0), (2, 0, 0)]
        curve = spline(points, steps=10)
        self.assertEqual(len(curve), 21)
        np.testing.assert_allclose(curve[[0, 10, 20]], points, atol=1e-9)
        np.testing.assert_allclose(arc(2, 0, 90)[[0, -1]], [(0, 0, 2), (2, 0, 0)], atol=1e-9)

    def test_places(self):
        self.assertEqual([round(p.turn) for p in around(4, 1)], [0, 90, 180, 270])
        self.assertEqual([round(p.turn) for p in around(4, 1, 0, 90)], [0, 30, 60, 90])
        self.assertEqual(len(around(8, 1, skip=(0, 7))), 6)
        self.assertEqual(in_line(3, (0, 0, 2))[2].position, (0, 0, 4))
        row = box(1, 1, 1).repeat(in_line(3, (2, 0, 0)))
        self.solid(row, 3)

    def test_mesh(self):
        self.solid(box(1, 1, 1).scaled(-1, 1, 1), 1)
        self.solid(box(1, 1, 1).turned((20, 30, 40)), 1)
        self.assertLess(volume(sphere(1).flipped()), 0)
        np.testing.assert_allclose(box(1, 1, 1).centered().vertices.min(0), (-0.5,) * 3)
        mixed = join((box(1, 1, 1), sphere(0.5).moved(y=2)))
        self.assertEqual((mixed.smooth, len(mixed.sharp) > 0), (40, True))
        self.assertEqual(box(1, 1, 1).key(), box(1, 1, 1).key())
        self.assertNotEqual(box(1, 1, 1).key(), box(1, 1, 1.01).key())
        wrong = box(1, 1, 1)
        wrong = Mesh(wrong.vertices, np.vstack((wrong.triangles[:1, ::-1], wrong.triangles[1:], [(0, 0, 1)])))
        self.assertIn("1 triangles have no area", wrong.problems()[0])
        self.assertIn("opposite sides", wrong.problems()[1])
        self.raises("Triangle 0", lambda: Mesh([(0, 0, 0)], [(0, 1, 2)]))
        self.raises("not a finite", lambda: Mesh([(0, 0, float("nan"))], []))

    def test_guide(self):
        guide = (Path(__file__).resolve().parents[2] / "docs/PYTHON-SDK.md").read_text(encoding="utf-8")
        examples = [block for block in re.findall(r"```python\n(.*?)```", guide, re.S) if "editor" not in block]
        names = {}
        for example in examples:
            exec(example, names)
        names["curtains"] = names["curtain"](1.3)
        meshes = {name: value for name, value in names.items() if isinstance(value, Mesh)}
        self.assertEqual(len(meshes), 15)
        for name, mesh in meshes.items():
            self.assertEqual(mesh.problems(), [], name)
        self.assertEqual((len(names["posts"]), len(names["fence"])), (10, 10))

    def test_reference(self):
        """The table of the guide has the arguments of the library."""
        guide = (Path(__file__).resolve().parents[2] / "docs/PYTHON-SDK.md").read_text(encoding="utf-8")
        rows = dict(re.findall(r"^\| `(\w+)` \| `([^`]+)`", guide, re.M))
        self.assertEqual(len(rows), 16)
        for name, arguments in rows.items():
            self.assertEqual(f"({arguments})", str(inspect.signature(getattr(goprevis, name))), name)
        self.assertAlmostEqual(goprevis.dome(2, 1.5).height_at(0), 1.5)
        self.assertEqual(goprevis.dome(2, 1.5).height_at(2), 0)

    def test_points(self):
        rounded = spline([(0.2, 0), (0.1, 0.5), (0.2, 1)])
        self.assertEqual((rounded.shape[1], tuple(rounded[-1])), (2, (0.2, 1)))
        self.raises("(x, y, z)", lambda: tube([(0, 0), (1, 1), (2, 0)], 0.1))
        self.raises("two numbers", lambda: extrude([(0, 0, 0), (1, 0, 0), (1, 1, 0)], 1))
        np.testing.assert_allclose(box(1, 1, 1).moved((1, 2, 3)).vertices, box(1, 1, 1).moved(1, 2, 3).vertices)
        np.testing.assert_allclose(box(1, 1, 1).scaled((1, 2, 3)).vertices, box(1, 1, 1).scaled(1, 2, 3).vertices)
        # Pleats of a long oval are equally wide and equally deep.
        ring = np.array(oval(1.5, 0.9, ribs=16, rib_depth=0.05, sides=256))[:, [0, 2]]
        crests = ring[::16]
        gaps = np.linalg.norm(np.roll(crests, -1, 0) - crests, axis=1)
        self.assertLess(gaps.max() / gaps.min(), 1.25)
        plain = np.array(oval(1.5, 0.9, sides=256))[:, [0, 2]]
        self.assertAlmostEqual(np.linalg.norm(ring - plain, axis=1).max(), 0.045, 6)

    def test_camera_named_like_a_part(self):
        class Editor:
            def scene(self, **_):
                return {"projectPath": None}

        def ids(first, second):
            build = Build(Editor(), "Set")
            for what in (first, second):
                build.add("Divan", box(1, 1, 1)) if what == "part" else build.camera("Divan", (0, 1, 5), target=(0, 0, 0))
            return {part.camera: part.id for part in build._parts.values()}
        self.assertEqual(ids("part", "camera"), {False: "Set.Divan", True: "Set.Divan-camera"})
        self.assertEqual(ids("part", "camera"), ids("camera", "part"))

    def test_names(self):
        self.assertEqual(_slug("Curtain 2", 54), "Curtain-2")
        self.assertNotEqual(_slug("Stůl", 54), _slug("Stul", 54))
        for text in ("Stůl", "a/b", "...", "x" * 90, "庭"):
            self.assertRegex(_slug(text, 54), r"^[A-Za-z0-9][A-Za-z0-9_\-]{0,53}$")
        self.assertEqual(_color("#ff0080"), (1, 0, 128 / 255))
        self.raises("#rrggbb", lambda: _color("red"))


if __name__ == "__main__":
    unittest.main()
