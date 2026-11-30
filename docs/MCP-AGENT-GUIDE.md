# Directing GoPrevis with an MCP client

Start with `get_program_guide` for the topic index, capability map and current editor operations. Use `search_program_help` to locate an English topic and `read_program_help` for its text. Each topic is also an MCP resource with a stable URI beginning `goprevis://help/`. Knowledge calls work before a scene opens.

## Choose your workflow

For version-specific behavior, check **current/connection**, **current/installation**, **current/archive** and **current/animation-editor**. For scene construction and film terminology, the **manual/** chapters cover the complete editor workflow. **agent/recipes** is this walkthrough. The tool descriptions and input schemas returned by **tools/list** specify the commands accepted by this installed server. They include project files, inspection, compatible library searches, batched animation editing and camera previews. Manual chapters also cover interactive features such as painting a pose with IK, AI Director and rendering a full MP4 or control-pass sequence. For a task that needs an editor-only operation, identify its actual menu or control from the corresponding topic.

## Read the scene before editing

1. Call `get_scene`. Read the project identity, selection, duration, FPS, playhead in seconds, active camera and revision. Page through matching objects if necessary. Read object bounds to determine floor height, door width, clearance, sight lines and spacing.
2. Call `get_properties` on a specific ID to obtain the exact channel path, unit, limits, current value and number of keys. Query `Transform.Rotation.Y` to inspect the hinge of a selected door leaf. The special ID `selected` resolves to the editor selection at call time. Prefer a stable object ID for an edit.
3. Call `search_library` for a model or motion. Use the returned ID and actor family. The ability to look up a pose in the library is independent of whether an operation is available to apply it.
4. Refresh `get_scene` after selecting an item, moving the playhead or a manual edit. Supply its revision to `apply_edits`. Put additions, path or motion operations and camera controls first, then property edits and keys. Use the revision again only if it still matches. A batch can contain up to 128 operations and forms one Undo step.
5. Inspect `preview_frame` from the intended camera at several times. The image shows the shot without editor handles. Check feet, facing direction, timing at a turn, the silhouette, screen direction and subject visibility. Describe the results and make a smaller corrective batch if needed. Save the shot explicitly with the project tools after the result has been accepted.

## World space and timing

Coordinates are metres, with Y up. Shot cameras look along their local −Z axis. Read the project's duration and frame rate instead of assuming 24 fps. A time in frames becomes seconds by dividing by FPS. Standard Euler transform channels and orbit sweeps use degrees. Asset forward axes and pivots can differ, so inspect the result before assigning large rotation offsets. Position bounds describe the evaluated geometry, which can extend away from the object's origin.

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

## Move a camera

For a continuous orbit, use the built-in orbit controller and a subject ID. A camera's travel path and its aim may also be authored independently through `camera_path` with timed `points` and optional `aimPoints`. Use `camera_follow` for a live Follow / Look at relationship. The subject's route can then change while the camera still tracks it.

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

## Save and exchange the result

Use `save_project_as` with an unused absolute path to create a new `.goprevis` or `.goprevispack`, and use `save_project` to update the current named project. `open_project` takes an existing path and a current revision; an unsaved scene needs a save before switching. Use actual tool schemas for required fields. Imported self-contained GLB models can be added from a path relative to the current project folder using `import_glb`. Choose a native scene archive to carry references, textures, models and motion sources together. The interchange GLB in the archive captures a single evaluated time. The editable timeline lives in the archive's native project. Read **current/archive** for the manifest and file layout.

The **manual/export** chapter describes full-shot output, frame sequences and synchronized guidance passes. Evaluate framing with MCP previews before delivering a render from **Export shot** in the editor.

To move the evaluated animation to another 3D tool, read **current/animated-export**. Call `export_animated_scene` with the revision and a new local .blend, .glb or .gltf path, then poll `get_scene_export_status` with its job ID. The .blend target uses the Blender executable configured on the editor computer.
