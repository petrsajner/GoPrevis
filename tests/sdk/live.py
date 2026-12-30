"""The SDK against a running editor. Everything happens in new projects in an own folder.

    python tests/sdk/live.py <pid of the editor> <empty folder>
"""
from math import cos, radians, sin
from pathlib import Path
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "tools/sdk"), str(ROOT / "examples/python")]

from goprevis import GoPrevisError, box, connect, cylinder, lathe, stairs  # noqa: E402
import goprevis.build  # noqa: E402
import pavilion  # noqa: E402

pid, folder = int(sys.argv[1]), Path(sys.argv[2]).resolve() / time.strftime("%H%M%S")
checks = 0


def check(condition, label):
    global checks
    if not condition:
        raise SystemExit(f"SDK_LIVE_FAILED {label}")
    checks += 1


def build(editor, dome=0.0, **options):
    with editor.build("Pavilion", **options) as b:
        pavilion.pavilion(b, dome)
    return b.result


editor = connect(pid=pid)
if editor.scene(limit=1)["unsaved"]:
    editor.save(folder / "Before.goprevis")
other = folder / "Other.goprevis"
editor.new(other)
with editor.build("Other") as b:
    b.add("Marker", box(1, 1, 1), "#ff0000")
editor.save()
before = other.read_bytes()

project = folder / "Pavilion.goprevis"
editor.new(project)
check(editor.scene()["totalObjects"] == 0, "a new project is empty")
start = time.monotonic()
result = build(editor)
seconds = time.monotonic() - start
parts = len(result.created)
check(parts > 40 and result.batches == 1 and not result.problems and not result.kept, f"one Undo step makes the whole set: {result}")
check(project.read_bytes().count(b"Pavilion.Dome") == 0, "building does not save by itself")
check(editor.scene(limit=1)["totalObjects"] == parts - 3, "everything is there")
editor._fresh("undo_edit")
check(editor.scene(limit=1)["totalObjects"] == 0, "and one Undo takes it back")
check(len(build(editor).created) == parts, "then it can be built again")
editor.save()
second = build(editor)
check(not second.created and not second.updated and not second.kept and len(second.unchanged) == parts, f"a second run changes nothing: {second}")
check(editor.scene()["totalObjects"] == parts - 3, "no duplicates")

# What an artist does between two runs.
editor.edit({"op": "set_item", "id": "Pavilion.Front", "position": [1, 2, 14]},
            {"op": "set_item", "id": "Pavilion.Curtain-2", "color": [0.1, 0.2, 0.9]},
            {"op": "set_item", "id": "Pavilion.Table", "position": [-1, 0.035, 0.9]},
            {"op": "set_path", "id": "Pavilion.Cup", "points": [{"time": 0, "position": [0, 1, 0]}, {"time": 1, "position": [1, 1, 0]}]},
            {"op": "key_property", "id": "Pavilion.Curtain-2", "path": "Transform.Position.X", "time": 1, "value": 1.2})
state = {o["id"]: o for o in editor.scene(includeBase=True)["objects"]}
third = build(editor, 0.35)
after = {o["id"]: o for o in editor.scene(includeBase=True)["objects"]}
cameras = {c["id"]: c for c in editor.scene(includeBase=True)["cameras"]}
check(set(third.updated) == {"Dome", "Finial"}, f"a higher dome writes two parts: {third}")
check(third.kept.get("Front") == ["position"] and third.kept.get("Curtain 2") == ["color"] and third.kept.get("Table") == ["position"] and len(third.kept) == 3, f"manual changes stay and are named: {third}")
check(cameras["Pavilion.Front"]["base"]["position"] == [1, 2, 14], "the camera stays where it was put")
check(set(after) == set(state) and all(after[i] == state[i] for i in after if i not in ("Pavilion.Dome", "Pavilion.Finial")), "other parts, their paths and keys are untouched")
low, high = state["Pavilion.Dome"]["bounds"], after["Pavilion.Dome"]["bounds"]
check(low["min"] == high["min"] and abs(high["max"][1] - low["max"][1] - 0.35) < 1e-3 and abs(high["max"][0] - low["max"][0]) < 1e-3, "the dome grows by 35 cm above the same lower ring")
check(abs(after["Pavilion.Finial"]["position"][1] - state["Pavilion.Finial"]["position"][1] - 0.35) < 1e-4, "the finial follows")

# Undo is not a manual change.
editor._fresh("undo_edit")
undone = build(editor, 0.35)
check(set(undone.updated) == {"Dome", "Finial"}, f"after Undo the same run writes it again: {undone}")

# Somebody moves a camera between two batches.
goprevis.build.Build.BATCH = 1500
edit, moved = editor.edit, []


def interrupted(*operations, revision=None):
    if len(moved) == 1:
        editor._fresh("apply_edits", operations=[{"op": "set_item", "id": "Hall.View", "position": [3, 3, 3]}])
    moved.append(len(operations))
    return edit(*operations, revision=revision)


editor.edit = interrupted
with editor.build("Hall", at=(30, 0, 0), turn=90) as b:
    b.camera("View", (0, 1.6, 6), target=(0, 1, 0))
    for i in range(8):
        b.add(f"Pillar {i}", cylinder(0.3, 3, bevel=0.05), "#808080", at=(i, 0, 1))
editor.edit = edit
goprevis.build.Build.BATCH = 60000
scene = editor.scene(includeBase=True)
view = next(c for c in scene["cameras"] if c["id"] == "Hall.View")
check(b.result.batches > 2 and len(b.result.created) == 9 and view["base"]["position"] == [3, 3, 3] and "View" in b.result.kept, f"a change between batches stays: {b.result}")
pillar = next(o for o in scene["objects"] if o["id"] == "Hall.Pillar-3")
check(abs(pillar["position"][0] - 31) < 1e-4 and abs(pillar["position"][2] + 3) < 1e-4, f"a turned set stands where it should: {pillar['position']}")

# A shorter script removes its own parts, not the ones somebody worked on.
editor.edit({"op": "set_item", "id": "Hall.Pillar-6", "color": [1, 0, 0]})
with editor.build("Hall", at=(30, 0, 0), turn=90) as b:
    b.camera("View", (0, 1.6, 6), target=(0, 1, 0))
    for i in range(6):
        b.add(f"Pillar {i}", cylinder(0.3, 3, bevel=0.05), "#808080", at=(i, 0, 1))
check(b.result.removed == ["Pillar 7"] and "Pillar 6" in b.result.kept, f"removed and kept parts: {b.result}")

# Errors say which part, and nothing of a broken script is written.
revision = editor.scene(limit=1)["revision"]
for wrong, words in ((lambda b: b.add("Lid", box(1, 0, 1)), "height"), (lambda b: [b.add("Lid", box(1, 1, 1)) for _ in range(2)], "Lid"),
                     (lambda b: b.add("Lid", "box"), "Lid"), (lambda b: b.add("Lid", box(1, 1, 1), "red"), "#rrggbb")):
    try:
        with editor.build("Broken") as b:
            b.add("Fine", box(1, 1, 1))
            wrong(b)
        check(False, f"no error about {words}")
    except (ValueError, TypeError) as error:
        check(words in str(error), f"{words}: {error}")
try:
    editor.edit({"op": "create_mesh", "id": "ok", "geometry": box(1, 1, 1).geometry()}, {"op": "create_mesh", "id": "bad", "geometry": {"vertices": [[0, 0, 0], [1, 0, 0], [2, 0, 0]], "triangles": [0, 1, 2]}})
    check(False, "a triangle without an area is refused")
except GoPrevisError as error:
    check("bad" in str(error), f"the operation is named: {error}")
check(editor.scene(limit=1)["revision"] == revision, "nothing was written")

# Another project opened meanwhile stays as it is.
editor.save()
late = editor.build("Late")
late.add("Crate", box(1, 1, 1))
editor.open(other)
try:
    late.apply()
    check(False, "a build must not go into another project")
except GoPrevisError as error:
    check("switched" in str(error), str(error))
check(other.read_bytes() == before and not editor.scene(limit=1)["unsaved"], "the other project did not change")

# Closed and opened again, everything is still recognised.
editor.open(project)
again = build(editor, 0.35)
check(not again.created and not again.updated and again.kept == third.kept, f"after opening again: {again}")
forced = build(editor, 0.35, keep_manual=False)
check(set(forced.updated) == {"Front", "Curtain 2", "Table"} and not forced.kept, f"keep_manual=False takes everything back: {forced.updated} {forced}")
copy = folder / "Copy.goprevis"
editor.save(copy)
check(not build(editor, 0.35).updated and copy.with_name("Copy.build.json").exists(), "a copy keeps its record")

# Without the record nothing is doubled and nothing made by hand is lost.
editor.edit({"op": "set_item", "id": "Pavilion.Cup", "position": [0, 2, 0]})
copy.with_name("Copy.build.json").unlink()
lost = build(editor, 0.35)
check(not lost.created and not lost.removed and lost.kept == {"Cup": ["position"]}, f"without a record: {lost}")
check(not build(editor, 0.35).updated, "and the next run is quiet again")
editor.save()
try:
    connect(pid=1)
    check(False, "an unknown process")
except GoPrevisError as error:
    check(str(pid) in str(error), str(error))

# The same light in the editor, after opening again, in a render and in an exported selection.
from io import BytesIO  # noqa: E402
from PIL import Image, ImageChops  # noqa: E402

shapes = folder / "Shapes.goprevis"
editor.new(shapes)
with editor.build("Shapes") as b:
    b.add("Column", cylinder(0.5, 2, sides=24), "#cccccc", at=(-1.3, 0, 0))
    b.add("Dome", lathe([(1 * cos(radians(a)), 1.2 * sin(radians(a))) for a in range(0, 90, 6)] + [(0, 1.2)], ribs=12, rib_depth=0.06), "#ddaa44", at=(0, 0, -0.5))
    b.add("Vault", (cylinder(0.6, 1.4, sides=32)).flipped(), "#88aacc", at=(0.2, 2, -0.5))
    b.add("Steps", stairs(3, 1, 0.2, 0.3), "#cccccc", at=(1.6, 0, 0.5))
    b.add("Cushion", box(0.5, 0.5, 0.2, bevel=0.1), "#aa3344", at=(1.6, 0.6, -0.2), turn=(-15, 20, 0))
    b.camera("Side", (3, 2, 6), target=(0.2, 0.9, 0))
editor.edit({"op": "add_object", "id": "sun", "assetId": "directional_light", "position": [0, 5, 0], "rotation": [-30, 65, 0]})
picture = lambda data: Image.open(BytesIO(data) if isinstance(data, bytes) else data).convert("RGB")
seen = picture(editor.preview(folder / "shapes.png", "Shapes.Side"))


def equal(other, label):
    # Anti-aliasing of edges may differ, shading of surfaces may not.
    different = sum(ImageChops.difference(seen, other).convert("L").histogram()[7:]) / (seen.width * seen.height)
    print(f"{label}: {different:.3%} of the picture differs")
    check(different < 0.004, label)


editor.save()
selected = [o["id"] for o in editor.scene()["objects"]]
part = folder / "Selection.goprevis"
editor._fresh("export_selection_project", path=str(part), objectIds=selected, cameraIds=["Shapes.Side"], preserveIds=True)
job = editor._fresh("render_batch", outputDirectory=str(folder / "render"), width=seen.width, height=seen.height, passes=["color"], jobs=[{"id": "side", "cameraId": "Shapes.Side", "frames": [0]}])
while (status := editor.call("get_render_batch_status", jobId=job["jobId"]))["state"] == "running":
    time.sleep(0.2)
check(status["state"] == "completed", f"render: {status}")
equal(picture(next((folder / "render").rglob("000000.png"))), "render_batch")
editor.open(other)
editor.open(shapes)
equal(picture(editor.preview(camera="Shapes.Side")), "after opening again")
editor.open(part)
equal(picture(editor.preview(camera="Shapes.Side")), "exported selection")
print(f"SDK_LIVE_PASSED {checks} checks, {parts} parts in {seconds:.2f} s")
