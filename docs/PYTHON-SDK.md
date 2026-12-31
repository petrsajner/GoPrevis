# Model a set with Python

The `goprevis` SDK builds sets for previs in the open editor: shapes, curves and repeated parts instead of hand-made triangles. It comes with the Python environment of GoPrevis and talks to the editor through the same MCP tools. A script holds the parameters of the set. Run it again after a change: only the parts that differ are written, and what somebody moved, painted or framed by hand stays.

The complete sample is `examples/python/pavilion.py`: terrace, balustrade, columns, curtains, ribbed dome and furniture, each in its group.

## Start

1. Ask `get_python_environment` for the interpreter path, or copy it from **Settings > Blender & Python**.
2. Open GoPrevis with **Allow local AI agents (MCP)** on.
3. Write a script in the project folder and run it with that interpreter.

```python
from goprevis import connect, box, cylinder, around

editor = connect()
with editor.build("Gazebo") as b:
    stone = b.material("Stone", "#d8cbb0")
    b.add("Floor", cylinder(3, 0.2, bevel=0.03), stone)
    b.add("Column", cylinder(0.15, 3), stone, at=(0, 0.2, 0), places=around(8, 2.6))
    b.camera("Front", (0, 1.7, 11), target=(0, 1.6, 0), lens=35)
print(b.result)
editor.preview("front.png", "Gazebo.Front")
editor.save()
```

`connect()` finds the running editor. With more editors open, choose one by its project or process: `connect(project="D:/film/Set.goprevis")`, `connect(pid=1234)`. `editors()` lists them. `editor.new(path)` starts an empty project and `editor.open(path)` opens one; both need the current work saved.

The format of the project gives pictures their shape: `editor.shot(width=1120, height=700)`. `editor.preview(file, camera, width=1120)` then renders the whole frame. `b.light(studio=True, background="#9fb8cc")` turns on a key light with shadows and sets the background.

Building changes the scene only. `editor.save()` writes the project to disk, `editor.save(path)` saves it under a new name.

## Axes and pivots

- Metres and degrees. X goes right, Y up, and -Z away from a camera that is not turned.
- Shapes stand on Y = 0 with the pivot in the middle under them. `centered()` moves the pivot to the middle of the shape. `extrude()` keeps the coordinates of its outline, with half of the thickness on each side of Z = 0. Stairs start at Z = 0 and climb towards -Z. When the floor above is the last step, make one step fewer, so that two surfaces do not lie in one plane.
- `turn` is an angle around Y, or `(X, Y, Z)` like in Properties.
- `at` and `turn` of `editor.build()` move the whole set.

## Shapes

```python
from goprevis import *

table_top = box(1.6, 0.05, 0.8, bevel=0.01)
pillow = box(0.45, 0.45, 0.2, bevel=0.1)
cone = cylinder(0.5, 1.2, top=0)
ball = sphere(0.4)
steps = stairs(5, width=2, rise=0.17, run=0.3)
bracket = extrude([(0, 0), (0.4, 0), (0.4, 0.1), (0.1, 0.4), (0, 0.4)], depth=0.05)
```

| Shape or path | Arguments and defaults |
|---|---|
| `box` | `width, height, depth, bevel=0, segments=3` |
| `cylinder` | `radius, height, top=None, bevel=0, sides=48, segments=3`; `top` is the upper radius, 0 makes a cone |
| `sphere` | `radius, sides=48, rings=24` |
| `stairs` | `steps, width, rise, run` |
| `extrude` | `outline, depth` |
| `lathe` | `profile, sides=48, sweep=360, start=0, ribs=0, rib_depth=0.1, smooth=40` |
| `dome` | `radius, height, ribs=0, rib_depth=0.03, thickness=0, sides=64, rings=16, smooth=40` |
| `loft` | `sections, steps=1, caps=True, smooth=40` |
| `oval` | `radius_x, radius_z=None, y=0, ribs=0, rib_depth=0.1, sides=64, at=(0, 0)` |
| `sweep` | `section, path, scale=1, upright=True, smooth=40`; `scale` can be a list with a number for every point |
| `tube` | `path, radius, sides=12, scale=1` |
| `arc` | `radius, start=0, sweep=180, y=0, sides=48` |
| `circle` | `radius, y=0, sides=64` |
| `spline` | `points, closed=False, steps=12` |
| `around` | `count, radius, start=0, sweep=360, y=0, skip=(), face=True`; `face` turns every copy outwards |
| `in_line` | `count, step, start=(0, 0, 0), turn=0, skip=()` |

Angles around Y start at +Z, towards the camera, and grow to +X, to the right. Rib depth is a fraction of the radius.

A build has `material(name, color)`, `group(name, at=(0, 0, 0), turn=0)`, `add(key, mesh, material=None, at=(0, 0, 0), turn=0, scale=1, name=None, places=None)`, `change(key, ...)` with the same values, `camera(key, position, target=None, rotation=None, lens=35, name=None)`, `ground(height=None, visible=None)` and `light(studio=None, brightness=None, background=None)`.

A bevel larger than half of the shortest side is reduced to that half, with a warning that says so.

**Turned profiles.** `lathe` turns `(radius, height)` points around Y. With `sweep` it makes only a part of the circle and closes it with cut faces. `spline` rounds the profile.

```python
column = lathe([(0, 0), (0.29, 0), (0.29, 0.13), (0.18, 0.34), (0.15, 4), (0.3, 4.3), (0, 4.3)])
vase = lathe(spline([(0, 0), (0.12, 0.02), (0.2, 0.2), (0.07, 0.45), (0.1, 0.5)]).tolist() + [(0, 0.5)])
niche = lathe([(1, 0), (1.2, 0), (1.2, 2.4), (1, 2.4), (1, 0)], sweep=180)
onion = lathe([(2, 0), (2.2, 0.6), (1.4, 1.5), (0.2, 2), (0, 2.4)], ribs=24, rib_depth=0.03, sides=192)
```

**Curves.** `sweep` leads a closed section of `(right, up)` points along a path, `tube` makes a round bar. Paths come from `arc`, `circle`, `spline` or your own points. A handrail stays level when it climbs; `upright=False` lets the section follow the curve.

```python
rail = sweep([(-0.05, 0), (0.05, 0), (0.05, 0.06), (-0.05, 0.06)], arc(4, start=20, sweep=320, y=0.9))
rope = tube(spline([(-1, 2, 0), (0, 1.6, 0), (1, 2, 0)]), radius=0.02)
```

**Surfaces over sections.** `loft` joins closed sections, usually `oval`. The first and the last stay exactly where they are, so a curtain tied higher keeps both ends. `ribs` makes pleats, `steps` rounds the way between sections. A section of your own is a list of `(x, y, z)` points; all sections need the same number.

```python
def curtain(tie):
    pleats = dict(ribs=12, rib_depth=0.14, sides=96)
    return loft([oval(0.36, y=0, **pleats), oval(0.14, y=tie, **pleats), oval(0.5, y=4.4, **pleats)], steps=8)

canopy = loft([oval(1.5, 0.9, 0), oval(0.4, 0.25, 0.3), oval(0.03, 0.02, 0.6)], steps=6)
```

**Repeating.** `around` gives places on a circle or an arc, `in_line` in a row. `skip` leaves places out, for example the way in. A full circle does not repeat its first place. A plain list of `(x, y, z)` points is a list of places as well; `Place(position, turn)` adds an angle around Y.

```python
posts = around(12, 4, skip=(0, 1))
fence = in_line(10, (0.5, 0, 0))
balusters = cylinder(0.04, 0.8, sides=12).repeat(posts)
```

`mesh.repeat(places)` makes one object. `b.add(..., places=places)` makes a separate object on every place, named `Column 1`, `Column 2` and so on, which can be moved, painted and animated on its own.

**Own meshes.** `Mesh(vertices, triangles)` takes counterclockwise triangles seen from outside. Every mesh has `moved(x, y, z)`, `turned(degrees)` around Y or `turned((x, y, z))`, `scaled(size)` or `scaled(x, y, z)`, `centered()`, `flipped()`, `with_smooth(degrees)` and `repeat(places)`, and `a + b` joins two. `flipped()` is for a room or a vault seen from inside. `problems()` lists what will look wrong: triangles without an area, edges shared by more than two faces, neighbours facing opposite sides. A build puts the same list in `result.problems`.

## Smooth surfaces and sharp edges

Faces that meet at a smaller angle than `smooth` look like one curved surface. The shapes set it for themselves: a column is round, its base has clear edges, steps are flat. Change it with `with_smooth(degrees)`; 0 keeps every face flat. `Mesh(..., sharp=[(a, b)])` keeps chosen edges sharp whatever their angle. The same normals are in the editor, the saved project, an exported selection and `render_batch`.

`create_mesh` and `replace_model` of `apply_edits` take the same values directly: `smoothAngle`, `sharpEdges` as pairs of vertex indices, or ready `normals`.

## Groups

Everything a build writes lies in one group with the name of the set, so the whole set can be moved in the editor. `b.group` puts parts together inside it. A part belongs to the group it was added in; its place is then measured from the group.

```python
with editor.build("Pavilion") as b:
    gold = b.material("Gold", "#f0b750")
    with b.group("Roof", at=(0, 4.9, 0)):
        b.add("Dome", dome(2.2, 1.5, ribs=24), gold)
    b.camera("Front", (0, 1.9, 15), target=(0, 2.7, 0))
```

Groups can lie in groups. An ID is the name of the set and the key, with a hyphen for every space: `Pavilion.Curtain-2`. IDs do not change when a part moves to another group: `Pavilion` is the whole set, `Pavilion:Roof` the group and `Pavilion.Dome` the part. A camera with the same key as a part gets the ID `Pavilion.Divan-camera`. Cameras stay outside, so moving the set does not move them.

## Several objects with one shape

`b.add(..., places=...)` gives every place its own object. All share one model: a new shape in the script changes all of them, while position, colour and keys belong to each.

`b.change` gives one of them something else.

```python
with editor.build("Gazebo") as b:
    column = cylinder(0.15, 3)
    b.add("Column", column, "#d8cbb0", places=around(8, 2.6))
    b.change("Column 3", mesh=cylinder(0.15, 1.7), material="#b0a58c")
```

In the editor, **Make independent of the other N with this model** in the context menu does the same for a selected object. A model replaced in "all with this model" then leaves it alone.

## A dome that stays editable

`dome` gives a shape whose numbers stay in the project. Its lower ring has the given radius and stays the same when the height changes.

```python
roof = dome(2.24, 1.5, ribs=24, rib_depth=0.03, thickness=0.05)
```

The artist changes radius, height, ribs, rib depth, thickness, sides, rings and smoothing in **Properties**, by typing or by dragging a value. `b.follow` lets another part take one part of its position from the top of the dome:

```python
with editor.build("Pavilion") as b:
    b.add("Dome", dome(2.24, 1.5, ribs=24), "#f0b750", at=(0, 4.9, 0))
    b.add("Finial", cylinder(0.1, 0.6, top=0), "#f0b750")
    b.follow("Finial", "Dome", "top", offset=-0.05)
```

The editor works this out itself, so the finial moves while somebody drags the height, without running the script. `offset` is in metres along Y, in the group of the part; `axis="x"` or `"z"` follows along another axis. On a followed axis the `at` of the part does not count. An offset changed or a part disconnected in Properties stays that way in later runs, and the result names it `follow Y`. Without a script, `editor.follow(target, source)` connects two objects by ID and `editor.unfollow(target)` disconnects them. Both leave the object where it is at the playhead. `editor.scene()` lists under `follows` what an object follows.

To bring the hand of a person to something, use `editor.reach(person, time, target)` with IDs, or `at=(x, y, z)` for a place. The shoulder, the elbow and the torso follow. `until` keeps the hand there, `back` is when the arm is in its own motion again, and what the hand holds is put there. The answer has `reached`; when the place is too far, `moveBy` says where to move the figure. People of projects made before 0.34.6 have left and right swapped; `editor.scene()` marks them with `swappedSides`.

`roof.height_at(0.8)` says how high the dome is 0.8 m from its middle, for something that hangs from it. A dome is a set of numbers, not a mesh; `lathe` makes a vault that can be joined with other meshes.

`b.by_hand("Dome", "height", otherwise=1.5)` returns what somebody set in the editor, for shapes that have to be built differently then, for example a curtain as long as the dome is high. It works for every number of a shape and for `position`, `rotation`, `scale` and `color` of any part. **Convert to ordinary model** in Properties ends the editing by numbers; look, pivot, ID and links stay.

## Run the script again

A part is found by the name of its set and its key, so keep both when you change a script. The result tells what happened:

```text
created 0, updated 2, removed 0, unchanged 58
kept as changed by hand: Curtain 2 (color)
kept as changed by hand: Front (position)
```

- An updated part keeps its ID, keys, path and attachments.
- A value changed in the editor stays and is named in the result. `editor.build(name, keep_manual=False)` writes the values of the script again. For one object, **Take the values of the script** in Properties does it.
- An object with its own model (**Make independent of the other…** in its menu, or `ownModel` in `set_item`) keeps its geometry when the script changes the shape of all copies. The result names it with `own model` in every run until it shares the model again. Its place, color and name still follow the script.
- A part that is no longer in the script is removed, unless somebody changed it by hand.
- A part deleted in the editor stays deleted and is named as `deleted`. `keep_manual=False` brings it back.
- Undo in the editor is not a manual change: the next run writes the part again.
- Large sets are written in several batches, each one Undo step. When somebody works in the scene between two batches, the SDK reads it again, keeps that change and goes on.
- When another project is opened in the editor meanwhile, the build stops and says so. That project is not changed.
- An error in the script writes nothing. An error in one batch names the part; batches written before it stay in the scene and the next run continues from them.

What the script has written is noted in the project, next to each part. A copy of the project under another name can be built again as well. Properties show it as **Made by a script** together with what was changed by hand. A duplicate made in the editor belongs to nobody and no script touches it.

## Check the set

A build looks for wrong triangles and for floors in the plane of the ground on its own and puts them in `result.problems`. The rest is a question of its own, because parts of a set often overlap on purpose:

```python
editor = connect()
report = editor.check("ground", "meshes", "support", ids="Pavilion")
for problem in report["problems"]:
    print(problem["text"], problem["ids"])
cup = editor.check("intersections", ids="Pavilion.Cup", against="Pavilion:Furniture")
way = editor.check("clearance", route=[(0, 0, 6), (0, 0, 1.6)], minWidth=0.9)
print(way["clearance"]["width"], way["clearance"]["left"], way["clearance"]["right"])
```

- `ground`: an upper side in the plane of the visible ground flickers with it. Feet that only stand on the ground are fine. Set the ground with `b.ground(height=-0.75)` or hide it with `b.ground(visible=False)`.
- `meshes`: wrong indices, triangles without an area, neighbours facing opposite sides, bodies inside out.
- `intersections`: pairs that overlap by more than `tolerance` (0.01 m). A shallower overlap counts as a contact. Leave pairs out with `allowed=[(first, second)]` and objects with `ignore`.
- `support`: parts that no contact connects with the ground.
- `clearance`: the narrowest place, the lowest headroom and obstacles on a route for somebody `height` tall.

A group ID stands for everything in the group. Nothing is changed. The editor has the same check in **Scene > Check the set…**.

## Any other tool

`editor.call(name, **arguments)` calls any MCP tool. `editor.edit(operation, ...)` runs operations of `apply_edits` as one Undo step. `editor.scene()` returns all objects and cameras. `editor.look(position, target)` renders a picture from any place without adding a camera.

`set_item` of `apply_edits` changes stored values of an object or a camera without adding keys: `name`, `position`, `rotation`, `scale`, `color`, `focalLength`, the group in `parent`, the numbers of a dome in `shape` and `ownModel`. `follow_point` and `unfollow_point` connect and disconnect points. Position and rotation of an object in a group are measured from the group.

## Limits

- Materials are named colours. For textures and surface finish use `override_part_material` or an imported model.
- There are no boolean operations. Overlapping solids are fine for previs; leave openings out of the outline or the row.
- An outline must not cross itself, and it has no holes.
- The dome is the only shape with numbers in Properties. Change other shapes in the script.
- A check compares visible geometry at the current time. It finds problems of measurements; whether the set looks right is seen in the pictures.
