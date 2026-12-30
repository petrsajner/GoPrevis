"""The SDK against a running editor. Everything happens in new projects in an own folder.

    python tests/sdk/live.py <pid of the editor> <empty folder>
"""
from math import cos, radians, sin
import os
from pathlib import Path
import re
import sys
import time

ROOT = Path(__file__).resolve().parents[2]
sys.path[:0] = [str(ROOT / "tools/sdk"), str(ROOT / "examples/python")]

from goprevis import GoPrevisError, box, connect, cylinder, dome, lathe, stairs  # noqa: E402
import goprevis.build  # noqa: E402
from goprevis.build import WHOLE  # noqa: E402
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
check(editor.scene(limit=1)["totalObjects"] == parts - 2, "everything is there")
editor._fresh("undo_edit")
check(editor.scene(limit=1)["totalObjects"] == 0, "and one Undo takes it back")
check(len(build(editor).created) == parts, "then it can be built again")
editor.save()
second = build(editor)
check(not second.created and not second.updated and not second.kept and len(second.unchanged) == parts, f"a second run changes nothing: {second}")
check(editor.scene()["totalObjects"] == parts - 2, "no duplicates")

def objects():
    return {o["id"]: o for o in editor.scene(includeBase=True)["objects"]}


# What an artist does between two runs: the whole pavilion moves, a camera, a curtain, the table and a path.
editor.edit({"op": "set_item", "id": "Pavilion", "position": [2, 0, 1]},
            {"op": "set_item", "id": "Pavilion.Front", "position": [1, 2, 14]},
            {"op": "set_item", "id": "Pavilion.Curtain-2", "color": [0.1, 0.2, 0.9]},
            {"op": "set_item", "id": "Pavilion.Table", "position": [-1, 0.035, 0.9]},
            {"op": "set_state", "id": "night", "name": "Night"},
            {"op": "set_state_change", "id": "Pavilion.Dome", "stateId": "night", "values": {"Visible": 0}},
            {"op": "set_path", "id": "Pavilion.Cup", "points": [{"time": 0, "position": [0, 1, 0]}, {"time": 1, "position": [1, 1, 0]}]},
            {"op": "key_property", "id": "Pavilion.Curtain-2", "path": "Transform.Position.X", "time": 1, "value": 1.2})
manual = {WHOLE: ["position"], "Front": ["position"], "Curtain 2": ["color"], "Table": ["position"]}
state, states = objects(), editor.call("get_states")
third = build(editor, 0.35)
after = objects()
cameras = {c["id"]: c for c in editor.scene(includeBase=True)["cameras"]}
check(third.updated == ["Dome"], f"a higher dome writes one part: {third}")
check(third.kept == manual, f"manual changes stay and are named: {third}")
check(cameras["Pavilion.Front"]["base"]["position"] == [1, 2, 14], "the camera stays where it was put")
check(set(after) == set(state) and all(after[i] == state[i] for i in after if i not in ("Pavilion.Dome", "Pavilion.Finial", "Pavilion")), "other parts, their paths and keys are untouched")
check(after["Pavilion"]["position"] == state["Pavilion"]["position"], "the pavilion stays where it was moved")
check(editor.call("get_states")["changes"] == states["changes"], "the state still hides the same dome")
low, high = state["Pavilion.Dome"]["bounds"], after["Pavilion.Dome"]["bounds"]
check(low["min"] == high["min"] and abs(high["max"][1] - low["max"][1] - 0.35) < 1e-3 and abs(high["max"][0] - low["max"][0]) < 1e-3, "the dome grows by 35 cm above the same lower ring")
check(abs(after["Pavilion.Finial"]["position"][1] - state["Pavilion.Finial"]["position"][1] - 0.35) < 1e-4, "the finial follows")
check(abs(after["Pavilion.Column-1"]["position"][0] - 0.68) < 1e-4 and after["Pavilion.Column-1"]["parent"] == "Pavilion:Structure", "a column is in its group in the moved pavilion")

# Undo is not a manual change.
editor._fresh("undo_edit")
undone = build(editor, 0.35)
check(undone.updated == ["Dome"], f"after Undo the same run writes it again: {undone}")

# One column, then all of them.
content = lambda: [objects()[f"Pavilion.Column-{i}"]["base"]["model"] for i in range(1, 5)]
plain = content()
check(len(set(plain)) == 1, "columns share one model")


def columns(single=None, every=None):
    add = goprevis.build.Build.add
    goprevis.build.Build.add = lambda b, key, mesh, *a, **k: add(b, key, every if key == "Column" and every is not None else mesh, *a, **k)
    try:
        with editor.build("Pavilion") as b:
            pavilion.pavilion(b, 0.35)
            if single is not None:
                b.change("Column 2", single)
        return b.result
    finally:
        goprevis.build.Build.add = add


thick = columns(single=cylinder(0.3, 4.42))
check(thick.updated == ["Column 2"] and len(set(content())) == 2 and content()[0] == plain[0], f"one column changes alone: {thick}")
editor._fresh("undo_edit")
check(content() == plain, "Undo brings the column back")
square = columns(every=box(0.4, 4.42, 0.4))
check(square.updated == [f"Column {i}" for i in range(1, 5)] and len(set(content())) == 1 and square.batches == 1, f"all columns change in one step: {square}")
editor._fresh("undo_edit")
check(content() == plain and not build(editor, 0.35).updated, "and one Undo brings all of them back")
replaced = editor._fresh("apply_edits", operations=[{"op": "set_item", "id": "Pavilion.Column-3", "ownModel": True}, {"op": "replace_model", "id": "Pavilion.Column-1", "scope": "all", "geometry": box(0.4, 4.42, 0.4).geometry()}])
check(len(set(content())) == 2 and content()[2] == plain[2] and len(replaced["results"][0]["objects"]) == 3, "an independent copy keeps its model when the shared one changes")
check(all("shape" in build(editor, 0.35).kept[f"Column {i}"] for i in (1, 2, 4)), "a model replaced by hand stays")
editor._fresh("undo_edit")

# A copy that somebody made independent keeps its geometry when the script changes the shape of all, the first one as well.
for lone in (3, 1):
    editor.edit({"op": "set_item", "id": f"Pavilion.Column-{lone}", "ownModel": True}, {"op": "set_item", "id": "Pavilion.Dome", "ownModel": True})
    alone = objects()
    square = columns(every=box(0.4, 4.42, 0.4))
    after, others = objects(), [f"Column {i}" for i in range(1, 5) if i != lone]
    check(square.updated == others and square.kept[f"Column {lone}"] == ["own model"] and "Dome" not in square.kept, f"column {lone} is reported as kept: {square}")
    check(after[f"Pavilion.Column-{lone}"] == alone[f"Pavilion.Column-{lone}"] and content()[lone - 1] == plain[0] and len(set(content())) == 2, "its model, ID and mark stay")
    again = columns(every=box(0.4, 4.42, 0.4))
    check(not again.updated and not again.batches and again.kept == square.kept, f"the next run changes nothing: {again}")
    editor._fresh("undo_edit")
    higher = build(editor, 0.6)
    check(higher.kept["Dome"] == ["own model"] and not higher.updated and editor.build("Pavilion").by_hand("Dome", "height", 2.1) == 1.85 and objects()["Pavilion.Dome"]["base"]["model"] == alone["Pavilion.Dome"]["base"]["model"], f"an independent dome keeps its height and the finial stays on it: {higher}")
    with editor.build("Pavilion") as b:
        pavilion.pavilion(b, 0.35)
        b.change("Dome", dome(2.24, 1.85, ribs=12, rib_depth=0.03, sides=192, rings=23))
    check(b.result.kept["Dome"] == ["own model"] and not b.result.updated, f"and its other numbers: {b.result}")
    editor.edit({"op": "set_item", "id": f"Pavilion.Column-{lone}", "ownModel": False}, {"op": "set_item", "id": "Pavilion.Dome", "ownModel": False})
    check(not build(editor, 0.35).kept.keys() & {"Dome", f"Column {lone}"}, "sharing again, they follow the script")
editor.edit(*({"op": "remove_item", "id": f"Pavilion.Column-{i}"} for i in range(1, 5)))
gone = build(editor, 0.35)
check(all(gone.kept[f"Column {i}"] == ["deleted"] for i in range(1, 5)) and not gone.created, f"deleted parts stay deleted: {gone}")
check(set(build(editor, 0.35, keep_manual=False).created) == {f"Column {i}" for i in range(1, 5)}, "keep_manual=False makes them again")
editor.edit({"op": "set_item", "id": "Pavilion", "position": [2, 0, 1]}, {"op": "set_item", "id": "Pavilion.Front", "position": [1, 2, 14]},
            {"op": "set_item", "id": "Pavilion.Curtain-2", "color": [0.1, 0.2, 0.9]}, {"op": "set_item", "id": "Pavilion.Table", "position": [-1, 0.035, 0.9]})

# The dome is made from numbers. Somebody drags one of them; the script changes another.
editor.edit({"op": "set_item", "id": "Pavilion.Dome", "shape": {"height": 2.4}})
values = lambda: objects()["Pavilion.Dome"]["base"]["shape"]["values"]
dragged = build(editor, 0.35)
check(dragged.kept["Dome"] == ["height"] and values()["height"] == 2.4 and not dragged.updated, f"a height set by hand stays: {dragged}")
check(abs(objects()["Pavilion.Finial"]["base"]["position"][1] - 7.23) < 1e-4, "and the finial is on top of the dragged dome")
with editor.build("Pavilion") as b:
    pavilion.pavilion(b, 0.35)
    b.change("Dome", dome(2.24, 1.85, ribs=12, rib_depth=0.03, sides=192, rings=23))
check(values()["height"] == 2.4 and values()["ribs"] == 12 and b.result.kept["Dome"] == ["height"], f"the script still changes the other values: {b.result}")
editor.edit({"op": "set_item", "id": "Pavilion.Dome", "shape": {"height": 1.85}})
check("Dome" not in build(editor, 0.35).kept, "set back to the value of the script it is no manual change")

# The finial follows the top of the dome. What somebody changes about that stays; running again adds nothing.
finial = lambda: objects()["Pavilion.Finial"]
follows = lambda: [(f["axis"], f["sourceId"], f["point"], round(f["offset"], 4)) for f in finial().get("follows") or []]
same = build(editor, 0.35)
check(follows() == [("Y", "Pavilion.Dome", "top", -0.05)] and not same.batches and "Finial" not in same.kept, f"one point is followed: {follows()} {same}")
editor.edit({"op": "set_item", "id": "Pavilion.Dome", "name": "Cupola"})
editor.follow("Pavilion.Finial", "Pavilion.Dome", offset=-0.2)
moved = build(editor, 0.35)
check(moved.kept["Finial"] == ["follow Y"] and not moved.batches and follows()[0][3] == -0.2 and abs(finial()["base"]["position"][1] - 6.53) < 1e-4, f"an offset changed by hand stays, also under a renamed dome: {moved}")
editor.unfollow("Pavilion.Finial")
apart = build(editor, 0.5)
check("follow Y" in apart.kept["Finial"] and apart.updated == ["Dome"] and not follows() and abs(finial()["base"]["position"][1] - 6.53) < 1e-4, f"disconnected by hand it stays disconnected: {apart}")
back = build(editor, 0.35, keep_manual=False)
check(follows() == [("Y", "Pavilion.Dome", "top", -0.05)] and "Finial" in back.updated and abs(finial()["base"]["position"][1] - 6.68) < 1e-4, f"keep_manual=False connects it again: {back}")
follow = goprevis.build.Build.follow
goprevis.build.Build.follow = lambda *a, **k: None
dropped = build(editor, 0.35)
goprevis.build.Build.follow = follow
check(not follows() and dropped.updated == ["Finial"] and abs(finial()["base"]["position"][1]) < 1e-4, f"left out of the script it ends, and `at` counts again: {dropped}")
editor.follow("Pavilion.Finial", "Pavilion.Dome", offset=0.1)
goprevis.build.Build.follow = lambda *a, **k: None
own = build(editor, 0.35)
goprevis.build.Build.follow = follow
check(follows() == [("Y", "Pavilion.Dome", "top", 0.1)] and not own.batches, f"connected in the editor, a script that knows nothing of it leaves it: {own}")
build(editor, 0.35, keep_manual=False)
editor.edit({"op": "set_item", "id": "Pavilion", "position": [2, 0, 1]}, {"op": "set_item", "id": "Pavilion.Front", "position": [1, 2, 14]},
            {"op": "set_item", "id": "Pavilion.Curtain-2", "color": [0.1, 0.2, 0.9]}, {"op": "set_item", "id": "Pavilion.Table", "position": [-1, 0.035, 0.9]})

# Copies of an object and of a group.
editor.edit({"op": "copy_object", "id": "second", "sourceId": "Pavilion:Furniture", "position": [5, 0, 0]}, {"op": "copy_object", "id": "own", "sourceId": "Pavilion.Cup", "linked": False})
copied = objects()
check(copied["second.Pavilion.Table"]["parent"] == "second" and copied["second"]["parent"] == "Pavilion" and copied["second.Pavilion.Table"]["base"].get("built") is None, "a copied group has its own contents, which belong to no script")
check(copied["own"]["base"]["ownModel"] and copied["second.Pavilion.Cup"]["base"]["model"] == copied["Pavilion.Cup"]["base"]["model"], "linked and independent copies")
editor._fresh("undo_edit")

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
        b.add(f"Pillar {i}", cylinder(0.3 + i / 100, 3, bevel=0.05), "#808080", at=(i, 0, 1))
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
        b.add(f"Pillar {i}", cylinder(0.3 + i / 100, 3, bevel=0.05), "#808080", at=(i, 0, 1))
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
check(not again.created and not again.updated and again.kept == manual, f"after opening again: {again}")
forced = build(editor, 0.35, keep_manual=False)
check(set(forced.updated) == {WHOLE, "Front", "Curtain 2", "Table"} and not forced.kept, f"keep_manual=False takes everything back: {forced.updated} {forced}")
copy = folder / "Copy.goprevis"
editor.save(copy)
check(not build(editor, 0.35).updated and not list(folder.glob("*.build.json")), "a copy keeps what was written, without files beside it")
editor.edit({"op": "remove_item", "id": "Pavilion:Furniture"})
loose = build(editor, 0.35)
check(loose.kept["Furniture (group)"] == ["deleted"] and "group" in loose.kept["Table"] and objects()["Pavilion.Table"]["parent"] is None, f"a group removed by hand leaves its parts where they stand: {loose}")
editor._fresh("undo_edit")

# Checks before handing over.
start = time.monotonic()
report = editor.check("ground", "meshes", "intersections", "support")
print(f"check_scene took {time.monotonic() - start:.2f} s")
kinds = {(p["check"], p["kind"]) for p in report["problems"]}
print("The pavilion:", *(p["text"] for p in report["problems"] if p["check"] != "intersections"), f'{sum(p["check"] == "intersections" for p in report["problems"])} overlaps', sep="\n  ")
check(not any(p["check"] in ("ground", "meshes") for p in report["problems"]), "the pavilion has a clean ground and meshes")
editor.edit({"op": "set_property", "id": "scene", "path": "Scene.GroundHeight", "value": 0})
flicker = editor.check("ground")["problems"]
check({p["ids"][0] for p in flicker} == {"Pavilion.Paving", "Pavilion.Steps"} and all(p["groundHeight"] == 0 and p["surfaceHeight"] == 0 and p["suggestedGroundHeight"] == -0.75 for p in flicker), f"the paving lies in the ground: {flicker}")
check("Paving" in build(editor, 0.35).problems and editor.check("ground")["ground"]["height"] == 0, "a build says so and leaves the ground alone")
editor.edit({"op": "set_property", "id": "scene", "path": "Scene.GroundVisible", "value": 0})
check(editor.check("ground")["ok"], "no warning without the ground")
editor.edit({"op": "set_property", "id": "scene", "path": "Scene.GroundVisible", "value": 1}, {"op": "set_property", "id": "scene", "path": "Scene.GroundHeight", "value": -0.75})
pair = editor.check("intersections", ids="Pavilion.Carpet", against="Pavilion.Paving")
check(pair["ok"] and pair["distances"][0]["distance"] < 1e-3, f"the carpet lies on the paving: {pair}")
way = editor.check("clearance", route=[(0, 0, 4), (0, 0, 1.6)], ignore=["Pavilion:Textiles"])["clearance"]
check(not way["blocked"] and abs(way["width"] - 2 * 1.072) < 0.01 and {way["left"]["id"], way["right"]["id"]} == {"Pavilion.Column-1", "Pavilion.Column-2"}, f"between the columns: {way}")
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
# Format and light of the scene; what somebody sets by hand stays.
def lit(studio):
    with editor.build("Lit") as b:
        b.add("Box", box(1, 1, 1), "#ff0000")
        b.light(studio=studio, brightness=1.5, background="#336699")
    return b.result


def scenery():
    return {p["path"][6:]: round(p["value"], 3) for p in editor.call("get_properties", id="scene")["properties"]}


editor.new(folder / "Lit.goprevis")
editor.shot(width=1120, height=700)
lit(True)
with editor.build("Named") as b:
    b.camera("Box", (0, 2, 6), target=(0, 0.5, 0), name="Look")
    b.add("Box", box(1, 1, 1), "#00ff00")
check(not b.result.kept and editor.preview(camera="Look") == editor.preview(camera="Named.Box-camera"), "a camera has the key of a part and is found by name")
try:
    editor.preview(camera="Nobody")
    check(False, "an unknown camera")
except GoPrevisError as error:
    check("'Look'" in str(error), f"an unknown camera names the others: {error}")
check(picture(editor.preview(width=1120)).size == (1120, 700), "the format gives pictures their shape")
check((scenery()["StudioKeyEnabled"], scenery()["Brightness"], scenery()["BackgroundColor.B"]) == (1, 1.5, 0.6), f"light: {scenery()}")
check(not lit(True).updated, "nothing to write again")
editor.edit({"op": "set_property", "id": "scene", "path": "Scene.Brightness", "value": 2})
check("Scene.Brightness" in str(lit(False)) and (scenery()["StudioKeyEnabled"], scenery()["Brightness"]) == (0, 2), "a light changed by hand stays")
editor.save()

# A hand comes to an object; the arm follows.
editor.edit({"op": "add_object", "id": "anna", "assetId": "human-average", "position": [20, 0, 0]}, {"op": "add_object", "id": "jar", "assetId": "cylinder", "position": [20, 1.1, -0.45], "scale": [0.08, 0.1, 0.08]})
near = editor.reach("anna", 1, "jar", until=1.5, back=2)
far = editor.reach("anna", 3, at=(20, 1.2, -3))
check(near["reached"] and near["until"] == 1.5 and not far["reached"] and far["moveBy"][2] < -1 and "too far" in far["note"], f"reach: {near} {far}")
editor.save()

# Every example of the guide that talks to the editor, each in its own project.
guide = (ROOT / "docs/PYTHON-SDK.md").read_text(encoding="utf-8")
examples = [block for block in re.findall(r"```python\n(.*?)```", guide, re.S) if "editor" in block]
os.chdir(folder)
for number, example in enumerate(examples):
    editor.new(folder / f"Guide {number}.goprevis")
    if "editor.check(" in example:
        build(editor)
    names = {name: getattr(goprevis, name) for name in goprevis.__all__} | {"editor": editor}
    exec(example.replace("connect()", f"connect(pid={pid})"), names)
    editor.save()
    if "way" in names:
        check(abs(names["way"]["clearance"]["width"] - 1.4547) < 0.002 and names["report"]["problems"] == [], f"checks of the guide: {names['way']}")
check(len(examples) == 5, f"{len(examples)} examples ran")
print(f"SDK_LIVE_PASSED {checks} checks, {parts} parts in {seconds:.2f} s")
