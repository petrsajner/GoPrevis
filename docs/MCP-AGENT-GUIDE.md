# Directing GoPrevis with an MCP client

Start with `get_program_guide` for the topic index, capability map and current editor operations. Use `search_program_help` to locate an English topic and `read_program_help` for its text. Each topic is also an MCP resource with a stable URI beginning `goprevis://help/`. Knowledge calls work before a scene opens.

## Choose your workflow

For external asset-generation scripts that use NumPy or Pillow, call `get_python_environment` to find the interpreter for this installation. Pass the full interpreter path and the arguments `-E -s <script-path>` to your client's local process runner. A fresh Windows Setup can create this environment entirely offline. The geometry and inspection operations below run natively inside GoPrevis.

For version-specific behavior, check **current/connection**, **current/installation**, **current/archive** and **current/animation-editor**. For scene construction and film terminology, the **manual/** chapters cover the complete editor workflow. **agent/recipes** is this walkthrough. The tool descriptions and input schemas returned by **tools/list** specify the commands accepted by this installed server. They include project files, inspection, compatible library searches, batched animation editing and camera previews. Manual chapters also cover interactive features such as painting a pose with IK, AI Director and rendering a full MP4 or control-pass sequence. For a task that needs an editor-only operation, identify its actual menu or control from the corresponding topic.

## Read the scene before editing

1. Call `get_scene`. Read the project identity, selection, duration, FPS, playhead in seconds, active camera and revision. Page through matching objects if necessary. Read object bounds to determine floor height, door width, clearance, sight lines and spacing.
2. Call `get_properties` on a specific ID to obtain the exact channel path, unit, limits, current value and number of keys. Query `Transform.Rotation.Y` to inspect the hinge of a selected door leaf. The special ID `selected` resolves to the editor selection at call time. Prefer a stable object ID for an edit.
3. Call `search_library` for a model or motion. Use the returned ID and actor family. The ability to look up a pose in the library is independent of whether an operation is available to apply it.
4. Refresh `get_scene` after selecting an item, moving the playhead or a manual edit. Supply its revision to `apply_edits`. Put additions, path or motion operations and camera controls first, then property edits and keys. Use the revision again only if it still matches. A batch forms one Undo step. The number of operations is not capped; the size of a request is not limited.
5. Inspect `preview_frame` from the intended camera at several times. The image shows the shot without editor handles. Check feet, facing direction, timing at a turn, the silhouette, screen direction and subject visibility. Describe the results and make a smaller corrective batch if needed. Save the shot explicitly with the project tools after the result has been accepted.

## Extend a set behind the camera

Start with `get_scene` and note the shot camera and the time. Use `inspect_view` with `mode: "reverse_camera"` at that time to turn a temporary view through 180 degrees. For a room with a ceiling, request `mode: "top"` with `cutHeight` in world metres above the floor. Set `target` to a world XYZ point and `orthoSize` to the required span in metres. A custom perspective view accepts `position` and `target`. Its PNG and caption describe the vantage point without adding a camera to the shot.

Inspect an existing wall, column or door with `inspect_object`. Each row identifies a mesh path within its object and a surface index. Read the world-space bounds and material details. Use `query` and `offset` to find a particular molding. Pass its `path` back to `inspect_view` as `focusPart` alongside the owning `focusId` for a close view. Multiple surfaces can belong to the same mesh.

To repeat an existing detail, apply `copy_geometry` using its scene `sourceObjectId` and exact `sourcePart` path. Omit the part to copy the whole object's visible geometry. A copy captures the geometry at the current playhead. Give it an independent ID and animate its placement on the timeline. For a new door leaf, define its planar outline around the intended hinge and extrude it along local +Z. Supply the vertices once around the boundary in either order. Concave outlines work. Use separate solids for openings or detached pieces. A surface can inherit the UV-mapped finish from a specific material on an existing mesh. Position, rotation and scale refer to the new object's pivot.

For example, the following batch builds a 1.2-metre-wide door panel with clipped upper corners, places a hinge at its left edge and opens it by 75 degrees. Replace the sample position and timing with measurements from the actual set. Add optional `materialObjectId`, `materialPart` and `materialSurface` to the profile to use an inspected surface.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"extrude_profile","id":"west-panel","name":"West door panel","position":[-1.2,0,4],"profile":{"outline":[[0,0],[1.2,0],[1.2,2.1],[1.05,2.25],[0.15,2.25],[0,2.1]],"depth":0.08}},
    {"op":"key_property","id":"west-panel","path":"Transform.Rotation.Y","time":0,"value":0},
    {"op":"key_property","id":"west-panel","path":"Transform.Rotation.Y","time":2,"value":75}
  ]
}
```

Check the join from the side, the open silhouette from above and the result from the actual shot camera at the beginning, turn and end. For an enclosed room, a plan below the lintel shows the remaining clear width. Use `save_project_as` with a new archive name when a single transferable file is needed.

For a faceted finial, folded canopy or other nonplanar shape, use `create_mesh`. Supply `geometry.vertices` in local XYZ metres and `geometry.triangles` as a flat list of zero-based indices, counterclockwise when viewed from outside. Supply one pair in `geometry.uvs` per vertex for custom texture placement. Duplicate a vertex when its UV differs across a seam. The same material reference fields work on this geometry. Each creation makes an independent static mesh with animatable object properties. Faces are flat unless `geometry.smoothAngle` is set: faces that meet at a smaller angle then look like one curved surface, and `geometry.sharpEdges` lists edges, as pairs of vertex indices, that stay sharp.

For a whole set with columns, stairs, curtains or railings, write a script with the `goprevis` Python SDK instead of long lists of triangles; see [Model a set with Python](PYTHON-SDK.md), topic `agent/python`. It can be run again after a change and keeps what somebody adjusted by hand.

## Group, copy and check a set

The ground of an empty scene is visible at Y = 0. For a set whose floor lies there, first put the ground lower: `{"op": "set_property", "id": "scene", "path": "Scene.GroundHeight", "value": -0.75}`. `Scene.StudioKeyEnabled` set to 1 turns on a key light with shadows, `set_shot` with `id: "scene"`, `width` and `height` sets the format of the pictures. Objects and cameras share one set of IDs.

`create_group` makes an empty group; `parent` in `create_mesh`, `create_shape`, `copy_object` and the other creating operations places a new object inside it, in the coordinates of the group. `set_item` with `parent` moves an existing object into a group, or out of it with an empty string, and leaves it where it stands. Moving the group moves everything in it. `remove_item` of a group leaves its parts where they stand at the playhead.

Folders keep the scene tree in order for the artist and move nothing; a group moves its parts. `{"op": "set_folder", "id": "balcony", "name": "Balcony", "section": "set", "itemIds": ["railing", "cam_12"]}` makes a folder or changes it: `parentId` puts it into another one, `hidden` and `locked` work for everything inside. Sections are `cameras`, `characters`, `set` and `lights`. `set_item` with `folderId` moves one object or camera, an empty string takes it out. `remove_folder` leaves the contents in the scene. `get_scene` lists `folders` and the `folderId` of objects and cameras. Put larger sets into folders as you build them.

`copy_object` copies an object with its look, keys and path, and a group with everything inside. With `linked: true`, the default, both keep one model: `replace_model` with scope `all` changes them together. `linked: false`, or `set_item` with `ownModel: true`, makes one independent.

`create_shape` with `type: "dome"` and `shape: {"radius": 2.24, "height": 1.5, "ribs": 24}` makes a dome from numbers. Read them in `get_scene` with `includeBase: true` and change them with `set_item` and `shape`; only the values you send change. The artist edits the same numbers in Properties, so read them again before you build on them.

`follow_point` takes one part of the position of an object from a named point of another one: `{"op": "follow_point", "id": "finial", "sourceId": "dome", "point": "top", "axis": "Y"}` keeps a finial on a dome whatever its height becomes. The editor evaluates it at every time, in the space of the parent of the object. Without `offset` nothing moves at the playhead and the offset is worked out; sending it again with an `offset` changes that. `get_scene` lists `follows` with the source, point, offset and present value, and `base.shape.points` the points an object has. Keys, state values or another point on that axis are named and replaced only with `overwrite: true`; a circle is refused. `unfollow_point` disconnects and leaves the object where it is at the playhead; when the source moves in time, choose that time with `set_playhead` first. Removing the source, or giving it another model, disconnects as well and the answer lists it under `disconnected` with the value it `keeps`; run the batch with `dryRun: true` to see that beforehand.

Call `check_scene` before handing a set over. Without arguments it reports floors lying in the plane of the visible ground, broken meshes and parts that nothing carries. Ask for `intersections` with the `ids` of the objects you care about, and for `clearance` with a `route`. It never changes the scene: lower the ground with `set_property` and the path `Scene.GroundHeight` when the report suggests it.

## World space and timing

Coordinates are metres, with Y up. Shot cameras look along their local −Z axis. Read the project's duration and frame rate instead of assuming 24 fps. A time in frames becomes seconds by dividing by FPS. Standard Euler transform channels and orbit sweeps use degrees. Asset forward axes and pivots can differ, so inspect the result before assigning large rotation offsets. Position bounds describe the evaluated geometry, which can extend away from the object's origin.

To change the format or length before animating, use an initial `set_shot` operation with `id: "scene"` and the requested `duration` in seconds, `fps`, or both `width` and `height` in pixels. Use `remove_item` with an object's or camera's ID to remove a temporary stand-in during the same undoable batch.

For travel across the scene use a timed path. Its points are absolute world positions and their times are increasing shot seconds. **Constant speed** assigns intermediate arrivals by curve arc length; **Smooth authored** respects intermediate timing with continuous passage; **Authored** retains deliberate per-point easing or stops. A forward walk typically uses **orientToPath** enabled, zero authored yaw correction and compatible in-place mocap. Use clip animation for the body's gait, then the path for world travel and property keys for intentional corrections. Choose overlapping motion clips for a crossfade and a compatible idle or static ending when the figure stops.

## Open a hinged door

Inspect the leaf at the starting time. Check that its origin is the hinge, and note its initial Y rotation. For an eight-second shot, a leaf that starts at zero degrees can open over seconds 1–3. Replace every angle, time and ID with values appropriate to the scene. The JSON below is the **arguments** for `apply_edits`.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"key_property","id":"<hinged-leaf-id>","path":"Transform.Rotation.Y","time":1,"value":0,"easing":"Ease in/out"},
    {"op":"key_property","id":"<hinged-leaf-id>","path":"Transform.Rotation.Y","time":3,"value":75,"easing":"Linear"}
  ]
}
```

Preview the closed, midpoint and open poses. If a paired leaf swings in the opposite direction, use its own ID, pivot and signed angle.

## Walk around a corner

Find a prepared human model with `search_library` using `kind=models`. Search `kind=motions` for “walk” with the matching family. Inspect clip length and ensure the shot covers the whole route. The following batch is for a four-second walk; substitute actual catalogue IDs and an unused scene ID.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"add_object","id":"walker-01","assetId":"<model-id>","name":"Walker","position":[0,0,0]},
    {"op":"set_path","id":"walker-01","orientToPath":true,"timing":"Constant speed","points":[
      {"time":0,"position":[0,0,0]},{"time":2,"position":[0,0,-2]},{"time":4,"position":[2,0,-3]}]},
    {"op":"add_motion","id":"walker-01","motionId":"<walk-motion-id>","start":0,"duration":4,"loop":true,"inPlace":true}
  ]
}
```

Inspect the start, turn and end from an oblique camera. Check that the face and feet point along the route. For animals, choose the exact prepared rig family. Character correction keys can be added to joint channels returned by `get_properties`; the **manual/poses** and **manual/keyframes** topics explain how these combine with source motion.

## Reach for something

`reach` brings a hand of a person to an object or a place at a `time`. The shoulder, the elbow, the wrist and, when the arm is too short, the torso follow. Do not compute arm angles yourself. The result is ordinary pose keys.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"reach","id":"<actor-id>","hand":"RightHand","time":2,"targetId":"<cup-id>"},
    {"op":"attach_object","id":"<cup-id>","time":2,"targetId":"<actor-id>","bone":"RightHand"},
    {"op":"reach","id":"<actor-id>","hand":"RightHand","time":3.5,"targetId":"<actor-id>","bone":"Head","until":4},
    {"op":"reach","id":"<actor-id>","hand":"RightHand","time":5.5,"targetId":"<table-id>","back":6.5},
    {"op":"release_object","id":"<cup-id>","time":5.5}
  ]
}
```

- `targetId` alone: the hand grasps a small object from the side and touches a large one in front of the shoulder. With `position` it is a point in the space of the target, or of its `bone` or `part`; without `targetId`, `position` is in world metres. `bone: "Head"` is the mouth.
- What the hand holds at that time comes to the place instead of the fingers and stays upright. On a `targetId` it is put on top, at a `position` its origin arrives there.
- `from` is when the arm starts to move (0.6 s before, or the previous key), `until` keeps the hand there while the body or the target moves, `back` is when the arm is again in its own motion. Without `back` it stays. Without `hand` the closer one is used. `lean: false` keeps the torso.
- Write the operations in the order of time, and a reach before the hand-over at the same time.
- `RightHand` is the right hand of the person. Only people of projects made before 0.34.6 have the sides the other way round and keep them; `get_scene` marks them with `swappedSides: true`. Ask for the other hand there.
- The answer has `reached`, `point` and `leanDegrees`. When a place is too far, `note` says by how much and `moveBy` where to move the figure.

## Hand a prop over

Use `attach_object` when an actor or another object takes hold of a prop during the shot, and `release_object` when it lets go. Both work at a `time` and the prop does not jump: it is taken where it is, and it stays where it was left. Give `position` and `rotation` (degrees) to set the grip in the space of the bone or part instead. `bone` names come from `sample_scene` with `includeBones: true`; `part` is a path from `inspect_object`. With `until`, the prop is released at that time. `targetId` can also be a table or a tray.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"attach_object","id":"<cup-id>","time":1,"targetId":"<actor-id>","bone":"RightHand"},
    {"op":"release_object","id":"<cup-id>","time":2.5},
    {"op":"import_motion","id":"<cup-id>","file":"motion/cup-fall.json","start":2.5,"end":3.25}
  ]
}
```

While the prop is held, its transform keys are relative to what holds it; otherwise they are world values. `get_scene` lists `attachments` with the time, frame and holder of each part of the shot. Read them before a change: the user may have moved a hand-over by hand, and your edit should keep that. Use `move_hand_over` with `time` and `to`, or `remove_hand_over`, instead of attaching again. `keepMotion: true` keeps the motion that was already keyed after the hand-over.

## Import calculated motion

Write a fall, a bounce, a rolling stone or a camera move that you calculated or baked in Blender into a JSON file, and import it with one `import_motion` operation instead of thousands of keys. Do not send the shot through Blender for it: the motion lands in ordinary keys that the user can edit.

- `id` is the object or camera. With `"id":"scene"` every track goes to the item whose ID or unique name it has.
- `start` and `end` in seconds limit the section that is replaced. Without them it is the time the samples cover. Outside the section every frame stays as it is, including edits made by hand.
- `channels` limits the import to `position`, `rotation` or `scale`. `timeOffset` moves the samples in seconds.
- Keys on a straight line are left out. `tolerance` (0.00001 m) and `toleranceDegrees` (0.001) say how exactly; 0 keeps every sample.
- The result reports the keys written, how the file was read (`readAs`) and the distance to the previous motion at both ends (`jumpMetres`, `jumpDegrees`). A jump at the start of a fall means that the calculation did not begin where the hand let go.

The file states how its numbers are meant. Every field except `tracks` has a default:

```text
{
  "units": "m",                m, cm, mm, in, ft or metres per unit
  "axes": "z-up",              y-up (default, GoPrevis and glTF) or z-up (Blender)
  "quaternionOrder": "wxyz",   xyzw (default) or wxyz (Blender)
  "fps": 12,                   of the frame numbers; default: the project's
  "firstFrame": 1,             frame number at the start of the shot; default 0
  "startTime": 0,              seconds added to every time
  "space": "world",            world (default) or local: relative to the holder
  "interpolation": "linear",   linear, step, bezier or ease
  "tracks": [
    {"id": "Cup", "samples": [
      {"frame": 31, "position": [1.0, -2.0, 0.9], "rotation": [1, 0, 0, 0], "scale": [1, 1, 1]}
    ]},
    {"id": "Stone", "times": [0, 0.5], "positions": [[0, 0, 0], [0, 0, 1]]}
  ]
}
```

A track has either `samples` or the columns `frames` or `times` with `positions`, `rotations` and `scales`. Rotations are quaternions. World samples of a held object are converted to the space of its holder. In Blender, `object.matrix_world.decompose()` for every frame gives the three values; cameras need no correction either.

## Replace a model that is already in the scene

When you made a better version of a model, use `replace_model`; do not remove the object and import it again. Position, keys, children, camera targets, materials, hidden parts, states and checks stay. Parts are recognised by their geometry first and by name second, so a renamed or reordered node keeps its settings and the node that took over its name does not get them.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "dryRun": true,
  "operations": [
    {"op":"replace_model","id":"<curtain-id>","file":"curtain-v53.glb"}
  ]
}
```

- `dryRun: true` changes nothing and returns the plan: `objects` and `states` that use the model, `parts` (same, moved, changed, missing, added) and `uses`, the settings that depend on a part. Read it, then send the same batch without `dryRun`.
- `scope: "all"` (default) replaces the model in every object and state that has it. `scope: "this"` gives a single object its own version.
- When a part with settings has no counterpart, the batch stops and names the part and its settings. Say which part takes over with `partMap`, for example `{"Room/Curtain": "Room/Drape"}`, or give the settings up with `drop`.
- Without `file`, the file the model came from is read again. A project keeps its own copy of every model, so an overwritten source file changes nothing until you do this, and an earlier saved project still opens as it was.

## States of the scene

Do not copy a project to show the same place in another scene. A state is the one shared scene with a few differences, and a camera can have an exception of its own.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"set_state","id":"yard-15","name":"Scenes 15 and 16"},
    {"op":"set_state_change","id":"<bell-id>","stateId":"yard-15","visible":false},
    {"op":"set_state_change","id":"<sun-id>","stateId":"yard-15","values":{"Light.Energy":0.44}},
    {"op":"set_state_change","id":"scene","stateId":"yard-15","values":{"Scene.Brightness":0.61}},
    {"op":"set_state_change","id":"<gate-id>","cameraId":"<camera-id>","part":"Set/RoofHouse","visible":false}
  ]
}
```

- A change can hold `visible`, `position`, `rotation`, `scale`, any `values` from `get_properties`, or another model (`file`). A `part` takes `visible` only. Set `enabled: false` to switch a change off without losing it; keys are never deleted.
- The shown value is decided in this order: the change of this state for this camera, the camera's exception in every state, the change of the state, then keys and the shared value.
- `preview_frame`, `inspect_view`, `sample_scene`, `query_visibility` and the jobs of `render_batch` take `stateId` (`scene` = the shared scene) and `hide` (object IDs, or `actors` for the empty set). They do not change what the user has open. Use `set_working_state` only to show a state to the user.
- `get_scene` says why an object is hidden (`hiddenBy`), and `get_properties` returns the shown value, the `shared` one and `overriddenBy`. An edit of a shared value that a state covers succeeds and carries a `note`.
- `get_states` lists everything; with `compare` it returns the differences between two views. A shot can have a `stateId` in `set_shots`.
- States do not hold a camera's own position or lens. Add another camera for that.

## Check continuity

Say once what must stay visible, and check it again after every change of the set.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"set_check","id":"cup-k36","name":"Cup lands","cameraId":"<camera-id>","stateId":"scene","start":3.8,"end":6,
     "points":[{"objectId":"<cup-id>"},{"objectId":"<divan-id>","part":"Set/Corner"},{"name":"entrance","position":[106,4,-122]}]}
  ]
}
```

- `check_continuity` goes through every frame and reports the first bad one: `covered` with the object and part in the way, `out_of_frame`, `behind_camera`, `hidden` or `missing`, with the place in the picture and the depth. `expect` is `visible`, `in_frame` (a cover is fine) or `hidden` (must not be seen).
- When a cover is intended, add the object to `allowBlockers` instead of removing the check.
- `find_outdated_renders` compares the pictures of a `render_batch` with the scene as it is now and names the ones to render again and the objects that changed. A change outside the picture does not count; the shadow of an object outside the picture is not compared. Depth, masks and pose rendered by GoPrevis 0.33.0 to 0.34.6 are named too when a point light casts shadows, because they can be black; `render_batch` with `skipCompleted` renders such jobs again.
- Times in answers and manifests are exact. A time rounded to six decimals still means the same frame.

## Move a camera

For a continuous orbit, use the built-in orbit controller and a subject ID. A camera's travel path and its aim may also be authored independently through `camera_path` with timed `points` and optional `aimPoints`. With `aimPoints` the camera looks along that aim path for the whole move; a `targetId` is not needed. Use `camera_follow` for a live Follow / Look at relationship. The subject's route can then change while the camera still tracks it.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"add_camera","id":"orbit-01","name":"Orbit","focalLength":35},
    {"op":"camera_orbit","id":"orbit-01","targetId":"<subject-id>","radius":5,"height":1.5,"degrees":360,"start":0,"duration":6}
  ]
}
```

Preview the new camera by passing `cameraId: "orbit-01"` and different times to `preview_frame`. This does not require changing the active camera. For the camera to become active in the editor, use `select_item`.

## Set the lens

`set_camera_optics` changes only the values it receives: `sensorWidth` in millimetres (36 is full frame), `shiftX` and `shiftY`, `depthOfField`, `aperture`, `focusDistance` in metres and `focusTargetId` (an object that stays in focus; an empty text uses the distance). The shift is a part of the picture width as in Blender, so the numbers of a Blender camera can be passed on unchanged: positive `shiftY` shows more above while verticals stay vertical.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"set_camera_optics","id":"gate-000","sensorWidth":36,"shiftY":0.146,"depthOfField":true,"aperture":2.8,"focusDistance":6}
  ]
}
```

A cut-out of a picture equals a longer lens with a shift. For a cut-out of width `w` (as a part of the original width) whose centre lies `x`, `y` original widths right of and above the original centre, use `focalLength / w`, `shiftX = (originalShiftX + x) / w` and `shiftY = (originalShiftY + y) / w`. `sample_scene`, `query_visibility` and the matrices in `batch-manifest.json` include sensor and shift. The values also have property paths such as `Optics.ShiftY` for keys.

## Cut the scene into shots

The film is a list of shots. A shot is one camera filming a part of the scene, and the film plays the shots in the order of the list. All cameras film the same scene, so a cut is another shot with another camera; do not make one camera jump or animate the action twice. `start` and `end` are seconds of the scene. For continuous action the next shot starts where the previous one ended.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"add_camera","id":"close-anna","name":"Close on Anna","position":[1.2,1.6,2.1],"rotation":[-4,30,0],"focalLength":50},
    {"op":"add_shot","id":"s1","cameraId":"<wide-camera-id>","start":0,"end":3,"notes":"Both at the table"},
    {"op":"add_shot","id":"s2","cameraId":"close-anna","end":5.5,"notes":"Anna asks"},
    {"op":"split_shot","id":"s2","time":4.5,"newId":"s3","cameraId":"<wide-camera-id>"}
  ]
}
```

- `add_shot` continues where the last shot ends when it gets no `start`, and lasts to the end of the scene without `end`. `edit_shot` changes only the fields it receives. `split_shot` cuts a shot at a scene time and gives the part after the cut another camera. `remove_shot` takes a shot out of the film; the scene and the camera stay. `place` is the position in the film, 1 plays first.
- `set_shots` with `id: "scene"` replaces the complete list. Use it to write a new cut, and the four operations above for changes.
- `get_scene` returns the shots with `place`, scene times, `cutStart` (seconds from the beginning of the film), `stateId` and `notes`, together with `filmDuration`, `currentShotId` and the open `workspace`.
- After a change look at the film with `preview_cut`: one picture of every shot through its own camera and in its own state. `framesPerShot: 2` shows the first and last frame, which tells whether a camera move and the action fit the shot. `preview_frame` takes a `shotId`, or a `filmTime` for what the film shows at that moment.
- `set_workspace` with `workspace: "Cut"` and a `shotId` shows the shot to the user with the cameras as pictures and all shots below. `workspace: "Animate"` with a `shotId` opens the keys of just that part of the scene with the camera of the shot selected. Nothing in the scene changes. `workspace: "Set"` shows the scene without keys, for building it. `cameraPicture: "Large"` puts a picture beside the 3D view in Set and Animate, `"Small"` into its corner, and `"Off"` closes it; it is closed until somebody opens it. `pictureSource: "Film"` makes it show the cut at the playhead, each shot through its camera and in its state, `"Camera"` shows the active camera. Choose the workspace that shows your last change; the names `Layout` and `Camera` from earlier versions open Set.
- `export_cut` writes the film into a new folder: a folder and a video for each shot, `cut.mp4` with the sounds, a film for every further pass and `cut.edl`. `format: "storyboard"` makes a PDF and `format: "edl"` only the edit list. Poll `get_scene_export_status`. A job of `render_batch` takes `shotId` instead of a camera, a state and a range.
- When you remove a camera that shots use, the answer lists those shots. Give them another camera with `edit_shot`.

## Add sound

`set_sounds` with `id: "scene"` replaces the list of sounds. Each has `start` in scene seconds and either the `id` of an existing sound or the absolute `path` of a sound or video file. `offset` leaves out the beginning of the file, `duration` limits its length (without it the whole file plays), `volumeDb` changes its loudness and `muted` silences it. Read the list from `get_scene` first and send back the entries that should stay.

```json
{
  "expectedRevision": "<revision from get_scene>",
  "operations": [
    {"op":"set_sounds","id":"scene","sounds":[{"id":"<existing sound>","start":0},{"path":"C:\\Film\\steps.wav","start":2.5,"volumeDb":-6}]}
  ]
}
```

## Save and exchange the result

Use `save_project_as` with an unused absolute path to create a new `.goprevis` or `.goprevispack`, and use `save_project` to update the current named project. `open_project` takes an existing absolute path and a current revision; an unsaved scene needs a save before switching. By contrast, `import_glb`, `create_image_plane` and `override_part_material` require a project-relative path inside the saved project folder (for example `09c_Oberon.glb` or `oberon_clean.png`). Use `export_selection_project` to split a selected local sub-scene (with automatic parent, link and camera-target dependencies plus source provenance) into an independent portable project without touching the source file.

For multi-camera renders and verification without leaving GoPrevis, use `render_batch` (with `get_render_batch_status` / `cancel_render_batch`) to render exact frame lists or intervals and control passes (`color`, `depth`, `depth16`, `normal`, `segmentation`, `pose`) with `batch-manifest.json`, `sample_scene` for evaluated world transform and camera projection time series (inline or JSONL), and `query_visibility` for world-point projection, triangle raycasting against posed meshes/alpha cards and optional pixel-exact ID coverage.

To move the evaluated animation to another 3D tool, read **current/animated-export**. Call `export_animated_scene` with the revision and a new local .blend, .glb or .gltf path, then poll `get_scene_export_status` with its job ID. The .blend target uses the Blender executable configured on the editor computer.
