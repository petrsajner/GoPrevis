# GoPrevis 0.22.0 — Animation, workflow and control passes

See [Animation editor](docs/ANIMATION-EDITOR.md) for the property hierarchy, independent XYZ axes, value/speed graphs, interpolation handles, Work Area and playback-rate workflow, and [GoPrevis-User-Guide-EN.pdf](docs/GoPrevis-User-Guide-EN.pdf) for the English user guide for GoPrevis 0.32.1. New projects save as schema 14; existing grouped animation is preserved on load.

### Additions in 0.22.0 workflow update
- **Work Area (`WorkAreaData`):** `B`/`N`/`Shift+B`/`Shift+N`, draggable navigator handles, seamless looped playback inside `[Start, End]`, Clips timeline shading, persistence/Undo, and automatic export-range selection.
- **Control passes & batch export (`ControlPassRenderer`, `Png16BitWriter`):** synchronized **Color**, **Depth** (8-bit RGB8 or true lossless **16-bit grayscale PNG** with **Auto-fit** Near/Far scene measurement), **Normal** (view-space RGB normals), **Mask** (deterministic instance segmentation with `segmentationLegend` in `manifest.json`), **Pose**, plus per-camera selection and **All cameras** batch export.
- **Object & Bone Parenting (`ObjectParentData`):** `ATTACH / PARENT` inspector for object-to-object and object-to-rig-bone attachments (`InheritRotation`, world-pose preservation, cycle-safe topological evaluation, clean child detach on parent delete, serialized in project and `ShotContent`).
- **Hand-overs (`ObjectData.Attachments`):** sorted `AttachmentKeyData` with a time and a holder (object, bone or part; empty = world). From each time on, `Transform.*` keys are in the space of the holder; the last key before a hand-over holds, so spaces never blend. An object has either `Parent` for the whole shot or `Attachments`. `scripts/GoPrevisHandOvers.cs`, `scripts/GoPrevisMotionImport.cs`, `scripts/Services/MotionFile.cs`.
- **Scene states (`ProjectData.States`, `StateChanges`):** a `StateChangeData` belongs to a state, a camera or both and holds property values, a part's visibility or another model. `EvaluatePropertyState` applies the changes in force (state, camera, state and camera) above keys and shared values; nothing shared is written. `_sceneView` shows another state, camera or empty set for a preview, a measurement or a render. `scripts/GoPrevisStates*.cs`, `scripts/Scene/SceneStateData.cs`.
- **Model replacement:** `ModelPartMatcher` pairs the parts of two GLB files by a hash of their geometry, their place and their name. `ObjectData.ModelSource` remembers the imported file; the project holds its own copy, so saved revisions do not depend on it. `scripts/GoPrevisModelReplace.cs`.
- **Continuity checks (`ProjectData.Checks`):** rays to each point through the evaluated triangles, frame by frame. `ViewContent` makes a fingerprint of what a camera sees; `render_batch` stores it per picture (`views` in the manifest, details in `batch-views.json`) and `find_outdated_renders` compares it. `scripts/GoPrevisContinuity*.cs`.
- **Time of a frame:** `PropertyCurveRuntime.Reached` decides whether a key counts. Use it wherever a time meets a key: 49/12 and 4 + 1/12 differ in the last digit.
- **Distant shadows:** `StudioLighting.ShadowCasterReach` (4,000 m) with 32-bit shadow depth in `project.godot`; the two belong together.
- **Auto-Save & Crash Recovery (`RecoveryService`):** atomic `.tmp` + move recovery snapshots every 90 s when dirty, cleared on clean save/exit, recovery prompt on launch after unexpected shutdown. Each running editor writes into a folder of its own below `user://recovery` and holds `editor.lock` there while its snapshot exists, so editors that run side by side never read, overwrite or delete one another's snapshot. A starting editor claims the snapshots whose lock is free (their editor is no longer running) and offers them one at a time, newest first; a snapshot that 0.31.5 or older left directly in `user://recovery` is offered the same way.
- **Composition Guides & Orthographic Views:** editor-only `ShowRuleOfThirds` and `ShowSafeFrames` inside the camera aspect gate; `View` menu and `Numpad 7/1/3/5/0` quick axis views.
- **AI Director extensions:** optional soft limits (`MaxEstimatedUsd`, `MaxRequests`, default `0` = off) in Connection; AI scene plans support `ScenePropertyKeys`, `PropertyKeys` on objects/cameras, and cycle-checked `Parent` attachments.
- **Architecture & tests:** core services extracted under `scripts/Services/` (`ProjectDocumentStore` with bounded 120-step Undo/Redo, `AssetRuntimeCache` with LRU BVH/PackedScene caching, `AnimationChannelPolicy`, `AnimationBindingCache`, `EditorSelectionState`, `RecoveryService`); Godot integration tests moved to `tests/GodotIntegration/` and excluded from `ExportRelease`; fast pure-.NET unit tests in `tests/GoPrevis.Tests/`.

<img src="assets/goprevis.png" width="120" alt="GoPrevis icon">

# GoPrevis 0.20.0 — 3D control clips for AI video

GoPrevis prepares 3D control clips for AI video generation. Build the scene, direct character and object motion, frame the camera, and export synchronized color, depth and pose guidance. It uses Godot 4.7.2 .NET, C# and .NET 10. The application UI, dialogs and authored errors are English.

All scene building, animation, camera controls and exports work without AI or an API key. **AI Director is an optional assistant**; only its use requires a provider key and incurs provider AI charges. Final AI video generation happens in the external tool of your choice.

## User guide

The detailed [English PDF manual](docs/GoPrevis-User-Guide-EN.pdf) explains the complete beginner workflow, controls and shortcuts in 28 chapters. It includes real UI captures, independent camera paths, mocap and additive posing, all export passes, troubleshooting and the supplied street-flyover example. Dedicated chapters cover AI Director, external agents and set construction, Windows setup with private Python, scene archives, and Blender or glTF delivery. The portable package includes the same PDF beside the executable.

The editable manual source and reproducible ReportLab builder are in `docs/manual/`; run `python docs/manual/build_guide.py` with ReportLab and Pillow installed to generate `docs/GoPrevis-User-Guide-EN.pdf`.

## Run

The current local Windows portable output is `build/GoPrevis-0.22.0-Windows/GoPrevis.exe`. Keep GoPrevis.exe, GoPrevis.pck and data_GoPrevis_windows_x86_64 together. The portable Windows build includes its runtime; using it does not require the Godot editor or .NET SDK.

For development, open project.godot with Godot 4.7.2 .NET. Local tools are in the ignored .tools directory. The existing run.ps1 starts the source project; build.ps1 builds and exports Windows x64. Tests are not part of the build: after a change, run only the tests of the feature being worked on.

## Saving projects

**File → Save project as…** or **Ctrl+Shift+S** saves the current scene under a new name or in another folder and makes that copy active. The picker starts with the current filename and folder. Enter a name; `.goprevis` is appended automatically. Used sources are bundled in the copy's own `.assets` folder. The original project is preserved. **Save / Ctrl+S** writes subsequent changes to the active copy, including after Undo/Redo of edits made before Save As.

The top bar and native window title show the current project name. A new/unsaved scene shows **Untitled**. Hover over the header name for the full path. Long names shorten visually so the toolbar stays compact. Open, Save As, New scene and their applicable Undo/Redo actions update the displayed name.

An **asterisk (*)** beside the project name in the header and native title means the current content has unsaved changes. Successful Save/Save As clears it; Undo back to the saved content clears it too. Playback, scrubbing and navigation in the working view do not mark a project dirty. Changes to the active camera, animation, object/pose data and project settings are included.

Closing the application, opening another project, creating a new scene or opening the demo protects unsaved work with **Save / Discard / Cancel**. Save completes before the requested action; an untitled project first opens Save As. Cancelling that picker or a failed save cancels the pending action. Discard continues without saving; Cancel keeps the current project open. Active AI/export work is cancelled and allowed to restore the working scene before deciding whether it needs saving; completed AI provider work remains in the existing resumable session.

### Missing files

A project opens even when some of its files cannot be found or read. A missing model is shown as a red box that never appears in exported frames; an actor plays its remaining clips; a missing texture or camera background is left out. Nothing is removed from the project, and it can be edited and saved as usual. **File > Missing files…** lists what is missing and offers:

- **Choose file…** for the selected item. Other missing files in the same folder are found with it.
- **Search folder…** including its subfolders. Files are matched by name, by the name of the object or by the name of the motion clip.
- **Check again** after the files are back in their original place.

After a project is saved, the original model, motion and image files can be moved or deleted: GoPrevis continues from the copies in the `.assets` folder or in the scene archive.

## Removing timeline animation

Click the timeline element to select it, then press **Delete**. Motion clips (human and animal), transform/lens keys, path points, pose-correction keys and camera movement spans are removable. Right-click a clip for its **Delete** action; right-click a key removes the targeted key. Selected animation is visibly highlighted. After deletion the selection clears; another Delete without a selection does not remove another clip or a scene object.

Click a track label and press Delete, or right-click the label, to clear that entire animation track. Expanded Position/Rotation/Scale/Lens and joint rows affect only their own keys. The path span selects the complete path. The camera's whole animation track includes its movement and transform/lens keys. Models and cameras remain in the scene. Each removal is one Undo/Redo action.

Removing a motion preserves the actor's path, transforms and additive pose layer. Removing the last clip clears its fallback source and leaves the figure without source motion; it remains removed after save/reopen. Overlap blending on remaining clips is adjusted to the actual remaining neighbours. The inspector's Remove clip uses the same deletion operation. Text-entry controls keep Delete for editing text.

## AI Director

A set can also be written as a Python script with the `goprevis` SDK of the private Python environment (`tools/sdk`, [guide](docs/PYTHON-SDK.md)). It works through the MCP server of the open editor. What a script wrote is stored with each object and camera as `Built` (`scripts/Scene/BuiltPartData.cs`): the values and content keys at the time of writing. A value that differs now was changed by hand. The mark counts only while its `ItemId` equals the ID of its object, so a duplicate has none.

`ObjectData.Shape` holds the numbers of an editable shape (`Type`, `Version`, `Values`), `scripts/Scene/ShapeData.cs` turns them into a mesh. The mesh is stored as an ordinary model beside the project, so a program that does not know the type or a newer version still shows it. `ObjectData.OwnModel` keeps an object out of "all with this model". These fields are optional and the project format stays at version 14.

`check_scene` and **Tools > Check the set…** share `scripts/GoPrevisSceneChecks.cs`. The geometry is read at the current time on the main thread, split into connected shells and compared on a worker thread with a tree of triangles for each shell (`scripts/Scene/SolidGeometry.cs`). The depth of two overlapping bodies is the thinnest extent of the space they share, the depth of a cloth or another open surface how far it goes into the body. Below the tolerance it is a contact; two open surfaces only cross.

For extensions to an existing set, choose **Edit current scene**. The director can inspect the space behind a shot camera, render a top section through a roof and look closely at a named mesh. It can measure existing parts, reuse their geometry and materials, extrude a new planar outline into a solid or construct a custom triangle mesh from local vertices and UV coordinates. It can repeat a view on its staged draft to check the changes before applying them. The original camera and playhead are restored after inspection. The same construction operations are available through MCP. [Agent workflows](docs/MCP-AGENT-GUIDE.md)

The default is **GPT-6.2 Sol / High through OpenRouter**. Featured alternatives are GPT-6.2 Astra, Claude Fable 5.2 and Gemini 4 Neon. Budget choices are GPT-6 Luna, Claude Haiku 5.5 and Gemini 3.8 Flash. Existing direct OpenAI and Google connections remain available. Choose **Browse models…** to search compatible OpenRouter models by display name, provider or model ID and select a result. AI Director stores the canonical model ID for later requests.

Click **AI Director**, choose **New scene** or **Edit current scene**, describe the shot in Czech or English, and click **Build shot** (Ctrl+Enter). **View shot** enters the active camera; Space plays the timeline. A complete request is one Undo action. Subsequent prompts can modify the scene while preserving unrelated animation.

**Image and sketch input:** open **References**, import PNG/JPEG/WebP, or draw on the grid. Choose **Top view**, **Side view** or **Reference**, add notes explaining symbols, scale and object names, then **Add sketch**. Multiple images can accompany one description; **Remove selected** removes an attachment. Top view uses X right / -Z up; side view uses X right / Y up. These images are sent to the selected AI provider. They guide scene construction and are separate from per-camera viewport backgrounds.

**Saved work and Resume:** there is no application-wide token or request-count ceiling. The former 12-request / 45000-output-token / 180000-scene-character guards are removed. Paid responses, completed tools, staged scene sections, input images, usage and the starting scene are checkpointed locally. **Cancel** pauses; **Resume** continues the same saved request, including after an app restart. Resume restores its starting scene when needed, retaining your current scene in Undo. It reuses received provider work; later model requests still incur normal charges. Provider context and per-response limits still apply. Known model output capacity is requested; a provider-truncated response is saved and the director continues with smaller sections. Usage and draft counts remain visible while working or paused. A project has no object, camera or key count cap.

The model reads **get_program_guide**, searches real library IDs and measures prepared geometry through **get_asset_details**. It stages large scenes in sections using stable IDs, inspects the complete proposal, rehearses it in the real application, receives rendered camera and side-view gait filmstrips, and must **assess_preview** before applying the accepted planId. Unreviewed or invalid proposals cannot commit. The rehearsal restores the user's document and history. Actual skeletal feet, hips, toes and face measurements reject backward sliding independently of internal heading metadata. The model can revise and rehearse again. These checks do not guarantee ideal acting, composition or collision-free blocking for every prompt.

Normal human, animal and car travel uses a timed **Path**, tangent orientation and compatible in-place source animation. Semantic review catches keyframed route approximations, disabled path orientation, a forward actor rotated backward, duplicate root/path translation, sparse camera curves and conflicting controllers. Manual body corrections remain an additive layer above blended mocap. Explicit backward/sideways actions remain available. AI can also place static poses on real chair seats, sequence and blend motions, key transforms/lenses, add lights, set scene appearance and project dimensions/FPS. Linked cylinders can attach a leash to an animated human hand and dog bone; they follow the actual evaluated joints without rope physics.

Camera **Orbit** is analytic, with radius, angular sweep, height and timing; a full orbit has no baked position/rotation keys. Camera **Path** controls its own flight. **Animated aim path** independently controls pan/tilt; lens keys remain separate. Select a camera, expand **Camera movement**, and choose **Camera position path** or **Camera aim path** to edit points and arrivals. Smooth authored timing preserves pauses and arrivals while joining velocities continuously. Follow/Look at remains available. The trajectory appears in the viewport and a labeled movement span on the timeline. Shift transforms adjust the complete move. Format **13** adds independent aim paths and linked lines; formats 1–12 remain readable.

Use **Connection…** to enter your own provider API key. Windows stores it in GoPrevis's own operating-system credential entry; macOS/Linux manual keys are session-only, with provider environment variables available for reconnection. No other application is required for keys. When Vividia keeps an OpenRouter or Gemini key on the same Windows computer, **Use existing Vividia key** in the Connection dialog reads it from Vividia's own credential entry (`gis_openrouter_apikey` / `gis_apikey` under `com.vividia.personal-providers.v1`) without copying or changing it; **Stop using the Vividia key** returns to GoPrevis's own entry, which always takes precedence. The button appears only when Vividia has a key for the selected provider. No key is bundled or sent in projects, screenshots or exports. Nonsecret model preferences remain local. AI usage is billed by the selected provider. The tested delivery is Windows x64.

The model receives scene geometry rather than local source-file paths. It cannot execute scripts, choose arbitrary files, save projects, export files or alter credentials. Runtime failures preserve the scene/history and checkpointed draft. All committed content remains editable.

The model browser displays available OpenRouter rates per million input and output tokens. The source and freshness of the directory matter when comparing prices. Cached pricing, provider routing and context tiers can affect the final bill. Browse the [provider's model directory](https://openrouter.ai/api/v1/models) for current metadata.

**examples/city-street-15s.goprevis** is the actual Sol / High result from the supplied Czech street brief: four road lanes, opposing traffic, parked cars, pedestrians with walking dogs and connected leashes, trees and shop fronts. The camera pans, rises, crosses the street, descends beside the shop wall and finishes on the stationary couple's faces. Position path, aim path and framing remain editable. **Open city street demo.cmd** opens it directly; **city-street-preview.mp4** shows the complete shot. The director revised tree occlusion, storefronts and final framing through several real rendered previews. This run used 28 provider requests, 47526 output tokens and provider-reported usage of $0.9051937. Opening or playing the example makes no API call.

**examples/ai-smooth-orbit.goprevis** contains a real Sol / High directed curved walk and analytic camera orbit. Input/reference examples and actual model/render validation accompany the portable delivery.

## Editor improvements in 0.15.0

- **Save:** enter only a project name. `.goprevis` is appended automatically, including names such as `Shot 01.v2`. Explicit `.goprevis` names are not doubled; existing `.previs` projects remain supported.
- **Timeline selection:** drag a rectangle from empty track space to select keys across objects, cameras, paths, lens and additive pose tracks. Ctrl/Shift adds another region; Ctrl-click toggles a key. Expanded parameter rows select only their own XYZ key. **Delete** removes the selected keys in one Undo step. Drag the time ruler or the scrub slider to scrub; clip bodies and trim handles keep their existing behavior. Deleting a path diamond removes its waypoint and matching arrival time.
- **Proportional scale:** hold Shift to reveal the transform axes, then hold Ctrl while dragging a scale cube to scale XYZ together. All scale cubes turn yellow while Ctrl is held. Existing nonuniform proportions are retained. Ctrl still snaps move/rotate operations; Alt gives fine adjustment.
- **Lights:** open **Objects → 3D scene → Global lighting**, then choose **+ Point light** or **+ Directional light**. Select the light in the scene list to change **Enabled, Color, Intensity, Range** (point only) and **Cast shadows**. Shift exposes move/rotate controls. Lights are ordinary project objects with transform keys, duplication, Undo/Redo and portable save/reopen. Their handles are editor-only. Real-time shadows appear in the working view, camera preview, RGB frames and RGB video exports. The default scene remains neutral, with no explicit light. Shadows use raster shadow maps; this is not a path-traced renderer.

The portable example **examples/lights.goprevis** contains a box, a point light with shadows and a disabled directional light. Select either light and edit its properties to compare the setup.

Project format **11** stores independently editable lights; project formats **1–10** remain readable. Older app versions reject format 11 rather than reopening a light as a box.

AI Director is available in GoPrevis. Its typed scene commands and remaining design scope are documented in section 12 of NAVRH-GOPREVIS.md. Requests run only when Build shot is clicked.

## Rename and existing projects

The product and GitHub repository are now **GoPrevis**: [petrsajner/GoPrevis](https://github.com/petrsajner/GoPrevis). The Windows executable is **GoPrevis.exe**; the C# solution, assembly and source namespace use the same name. The app UI remains entirely English.

New projects use **.goprevis**. Existing **.genprevis** and **.previs** files, including source asset folders, still open directly. On the first regular start, GoPrevis imports saved user poses and file-picker preferences from the previous **GenPrevis** user profile (falling back to Previs). Existing GoPrevis files are kept, the source profile is untouched, and a one-time marker prevents re-importing deliberately deleted presets. Bundled source caches are recreated on demand.

The approved Windows icon is a blue shaded 3D mannequin on a light perspective grid floor, viewed obliquely from above. The PNG source and multi-size ICO are in `assets/goprevis.png` and `assets/goprevis.ico`.

## Repaired animal feet and motion placement

The twelve Quaternius rigs expose four complete foot chains. Their skin-weighted `IKFrontLeg` / `IKBackLeg` and toe bones are treated as real deforming joints and connected to the corresponding lower legs at runtime. Original authored animation transforms are converted into that hierarchy before blending; source GLB files remain unchanged. The pose inspector labels these joints as Front/Back foot and toes. Moving a knee or ankle carries its descendants and the actual paw mesh.

A newly placed animal's automatic Idle is a replaceable placeholder. The first library motion replaces it. A looping native walk/run fills the remaining shot (at least three seconds); the original short cycle is repeated rather than frozen after one jump. Explicitly authored clips still append and crossfade, and one-shot actions keep their original duration. Clip timing, source IN/OUT and Loop remain editable.

## Ready-made car shot

Double-click **Open car chase demo.cmd** beside GoPrevis.exe, or choose **File → Open car chase demo**. The example opens at frame zero in its following camera. Press **Space** to play. Saving prompts for your own project, preserving the supplied example.

The self-contained **examples/car-chase.goprevis** shot is 12 seconds at 25 fps: a parked blue car accelerates, follows a sweeping 90-degree road turn, decelerates and holds still with the camera for the final two seconds. **Car follow** uses live Follow + Look at bindings to the car, with no baked position/rotation keys; **Wide overview** shows the complete route. Select the car's Path track to inspect arrival keys and Bezier acceleration/deceleration. Changing the car’s path, arrival timing or manual transforms updates the following camera automatically. Every scene object is a built-in prop, so the project needs no imported model or motion file.

## One placement workflow

**Arrange** combines selection and movement. Click an object or camera, then drag its visible body or selection box across the horizontal plane at its current height. Ordinary dragging preserves its Y position. Hold **Shift** to use the complete XYZ transform gizmo: arrows move, cubes scale and rings rotate. There is no separate Select/Move workflow. Free vertical and spatial adjustments are available through the Shift handles. Each continuous drag is one Undo/Redo action.

Use **Pose** on a selected human or rigged animal to edit its body at the playhead. The inspector shows the current task and a back control rather than separate Object/Motion/Path/Pose tabs. Selecting a clip, path key, camera or figure opens the relevant context.

The left library has exactly five sections:

| Library | Visible groups and purpose |
| --- | --- |
| Models | People and Animals in one scrollable library |
| Objects | Furniture, Vehicles, Architecture, Nature and Props |
| Poses | Human poses arranged by posture and activity |
| Motions | Prepared human and animal motion clips |
| Cameras | Scene cameras, framing choices and camera movement presets |

The SCENE object list remains available below the library; Scene is no longer a separate library tab. Models and Objects use visible group headings, category filters and search. Camera moves live with Cameras.

Drag a model or object into the scene, adjust it with Arrange, and drag a compatible motion onto a figure when animation is needed. Dropping a motion onto empty space creates its matching figure. The application remains entirely English.

Object **Transform** tracks remain collapsed by default. Expand one to see grouped XYZ **Position, Rotation and Scale**; cameras also expose **Focal length**. Outside Pose mode, **K** or **Key transform** captures object transforms. Drag timeline diamonds to retime them or right-click to remove them.

## Project setup and camera references

Click the format in the header, such as **16:9 · 24 fps**, to open **Project setup**. Aspect presets include **16:9, 9:16, 1:1, 4:3, 3:2 and 2.39:1**, with any even pixel dimensions. Choose a preset such as **12, 23.976, 24, 25, 29.97, 30, 48, 50, 59.94 or 60 fps**, or type any other rate. 23.976, 29.97 and 59.94 are exactly 24000/1001, 30000/1001 and 60000/1001 in videos and edit lists. Frame times and key snapping follow it; changing fps preserves keys in seconds.

The camera picture, the gate in **Through camera**, camera-frustum drawings and framing presets use the selected aspect ratio. Clean still output uses the project dimensions; whole-shot export starts with that size and fps. Half/double export sizes retain the project ratio.

**Camera background…** below the camera preview opens the active camera’s reference controls, even while a scene object is selected. Alternatively select a camera in **SCENE**, expand **Camera background** near the top of Properties and choose **Load image / video…**. Each camera stores its own image/video, opacity, Fit / Fill cropping, visibility and video time offset. Switching cameras shows that camera’s guide; duplication copies independent settings. The section starts collapsed so transforms stay accessible. It appears behind 3D objects in camera views only. The working perspective remains unchanged. Video is muted and seeks to scene time, including reverse scrubbing; its last frame holds beyond the end. Playback uses one persistent CPU FFmpeg raw-RGB stream with asynchronous prefetch, rather than starting a process and decoding a PNG for every frame. The editor preview is limited to a 960-pixel long edge; original media remains unchanged. A sliding raw-frame cache has a 48 MiB budget per source, retaining at most two sources for camera switching. Cached scrubbing is immediate; an uncached seek may briefly wait for the matching frame. Ordinary playback has been verified with real 1080p H.264 at 25 and 30 fps through the application viewport. Reference pixels are never included in clean stills, MP4, PNG sequences, depth or pose passes.

The **Load image / video…** picker remembers its last browsed folder across cameras and application restarts, including a folder visited before cancelling. This is a local application preference, independent of scene Undo and project files.

## Live camera Follow and Look at

Select a camera in **SCENE** and expand **Follow / Look at** near the top of Properties. The section opens automatically for an already constrained camera.

- **Follow** controls position. Choose its target and adjust **Side**, **Height** and **Distance** in metres. Positive target-relative distance sits behind the target; negative distance puts the camera in front.
- **Look at** controls orientation. Choose the same or a different object, set an XYZ **Aim offset**, and adjust its own smoothness.
- **Target-relative offsets** rotate with the target’s heading. Disable this for fixed world-axis offsets.
- **Smoothness** is a lag in seconds: zero follows exactly; higher values ease the response. It is evaluated from absolute shot time, so scrubbing backward and exporting produce the same camera pose.
- **Match current view** derives offsets from the working camera. Ordinary camera XYZ, gizmo and pilot edits adjust live offsets or an angle correction. **Reset angle** removes the manual orientation correction.

Target paths, source motion and final manual transforms are evaluated before camera constraints. Editing a car path immediately updates its camera without generating new keys. The preview identifies **Follow**, **Look at** or both. Existing absolute camera keys are retained and resume when their corresponding constraint is disabled. Controlled key buttons are disabled with an explanation. A deleted target safely falls back to the source camera animation; Undo restores the binding. Choosing a framing or movement preset releases live constraints so the preset takes effect, with Undo support.

## Object paths and key timing

Select any object, including a car or static prop, and choose **Draw path**. Click points and finish with Enter / **Finish**. Its path has arrival-time diamonds on the timeline; drag them to adjust travel timing. Key **Position, Rotation and Scale** using the inspector diamonds or K, then change frame and edit again. Manual corrections remain above path motion, so a turn or height adjustment can be combined with driving along the curve.

Click a timeline diamond to open its **Interpolation** controls. Timing is attached to the selected key and affects the interval to the next key:

| Mode | Behavior |
| --- | --- |
| Linear | Constant interpolation rate |
| Ease in/out | Smooth acceleration and deceleration |
| Curved | Editable Bezier timing graph; drag its two handles |
| Stop | Zero speed and acceleration at both ends |
| Hold | Keep the current value until the next key, then jump |

The same timing data applies to object/camera transforms, camera lens keys, path arrivals and manual pose-correction keys. Group keys change all channels keyed at that time. Each curve-handle gesture is one Undo action. Timing controls stay hidden until a key is selected.

## Animal pose adjustments

Select a rigged animal and choose **Pose** or **Edit body pose**. The existing joint selector, Move / Rotate tools, Shift alternate tool and viewport handles work on its native skeleton. Moving a joint solves its ancestor chain with IK; descendants follow it. Root movement translates the skeleton. Rotation edits preserve the joint hierarchy. Head, spine, tail and limbs remain on the animal's own rig.

Edits create additive correction keys above the blended native clips. Expand **Pose corrections** on the timeline to inspect and retime keyed joints. **Save to My poses** captures a reusable static pose for that exact prepared animal model; dropping it on empty ground creates that model. Incompatible rigs reject the drop. Applying a stored pose replaces source clips, while entering the editor or saving a pose keeps them. Native IK preserves rig segment lengths but does not impose veterinary joint limits or automatically pin all four feet.

## Model and motion libraries

The library contains **290 model entries**: six prepared human variants, **19 rigged animals**, 255 imported props and the original procedural blockout shapes. The six new ordinary animals are **Cat, Dog, Pig, Sheep, Rabbit and Eagle**. Their source joints include connected upper/lower limbs and actual skin-weighted paws/claws; the pose editor hides unweighted rig controls. The models use ordinary animal proportions and practical metre-based placement scales. **No GobKit content is included.**

**Motions contains 558 entries**: 302 existing human cards (300 bundled CMU takes plus the recorded-walk sample and synthetic test), **84 new authored human animations**, and **172 native animal motions**. The free Standard versions of Universal Animation Libraries 1 and 2 contain 42 usable animations each, plus a calibration T-pose excluded from the browser. All 84 are retargeted to the application's prepared human figures and work with source blends, paths and additive body corrections. They include walking, jogging, crouching, swimming, sitting/standing transitions, talking, work, parkour and combat. These authored cycles are separate from recorded CMU mocap.

The new animal sources supply **17 native actions**. Cat/Dog have Idle and Walking; Pig/Sheep have Idle and Jump; Eagle has Flying and Idle; Rabbit includes Running, Jump, Guarding, Sitting and Dying actions. Source actions that are empty or only calibration stills are excluded. An animal receives only the motions compatible with its own skeleton. The application does not advertise walking/running clips for species whose source lacks them.

### Browse, find and reuse

Click **Expand** beside LIBRARY to widen the dock and show more thumbnail columns while keeping the scene visible. **Collapse** returns to the compact dock with two thumbnail columns, including space for its scrollbar. The library now gives most of its vertical space to browsing; the SCENE list remains below it. The continuous thumbnail grid replaces twelve-item pages. Only the selected detail preview loads and animates a source; the grid uses prepared thumbnail images.

Search accepts multiple words. Filter by **category, actor/species and source library**, then sort by Name, Category or Recently used. Select an item to see its preview, duration and source; drag it into the scene, double-click it, or use **Apply motion / add actor**. Selecting an asset alone does not place it in the scene.

Use **Favorite** to bookmark an item. The scope selector offers **All items, Favorites, Recently used** and your named collections. **Collection…** adds the current item to a collection or creates one. Searches, filters, selected items, scroll position, favorites, collections and recent usage are local preferences restored when returning to a library section or reopening the app. They are independent of scene Undo and saved projects.

Import personal BVH files through **Import BVH…** or File → Import motion. Human sources use the fixed prepared skeleton; the original CMU unit conversion remains 0.055 metres per source unit. Recorded takes are not guaranteed to form seamless loops; trim the desired action on the timeline.

Source-specific notices are in LICENSES/ANIMAL-CONTENT.md, LICENSES/COMMON-ANIMALS.md, LICENSES/UAL-MOTION-CONTENT.md, LICENSES/CMU-MOTION-CONTENT.md and LICENSES/PROP-CONTENT.md. The new assets are CC0, with creator credits and original license files retained. macOS/Linux delivery remains unbuilt and unverified.

## Scene display and object appearance

Open **Objects → 3D scene** for scene-wide settings. Its existing scrollable library contains the collapsible **Background**, **Global lighting** and **Display** groups; no additional library tab is needed.

- **Background → Color** changes the working-view and rendered-shot background.
- **Global lighting → Brightness** adjusts the neutral hemisphere fill from 0–400%. The default is 100%; a directional light remains optional.
- **Display → Ground** controls visibility, **Height** sets the ground plane in metres, and **Opacity** adjusts its display opacity. The editor grid follows the same height and visibility.
- **Object labels** is the global label switch. A selected object or camera also has its own **Show label** switch in Properties. Names update after renaming and remain excluded from PNG/MP4, depth and pose renders.

A selected object has a **Material** section with a color picker, RGB hex entry and a small swatch palette. The sketch-color override affects that instance's rendered materials; **Original materials** restores its authored palette. Model geometry, rigging and source files are preserved. Scene display, per-object colors and label switches are saved in the project and participate in Undo/Redo.

### Place on a support surface

**Place on ground** moves the selected object's currently evaluated lower bounds to the configured Ground height, including a posed or animated figure at the playhead. It works with the configured height even when the ground display is hidden.

**Place on object** enters a one-click placement operation: click an upward-facing supporting surface in the scene; Esc cancels. It uses the target's real mesh surface rather than the top of a broad object box. For a seated human, the support reference is the pelvis/thigh contact area, so the figure sits on the seat instead of placing its feet on it. Other poses and objects use their lower bounds.

Placement translates the object and preserves its orientation, body pose, source clips and pose corrections. Existing transform keys/Auto key are respected at the playhead. It does not reshape a body or run an automatic contact/foot-locking solver; use Pose to adjust individual limbs after placing the figure.

## Static poses

**Poses** contains **118 ready-made human body poses** in nine categories: standing and gestures, chair and floor sitting, kneeling, crouching, lying down and action/interaction positions. Search by name or category and drag a pose onto a prepared human figure. Dropping a pose onto empty ground creates a posed average-adult figure there. The other human body variants retain their proportions when a pose is applied.

A posed figure holds its shape for the entire scene without a motion clip. Applying a library pose deliberately replaces that figure's current source clips and clears its correction tracks; Undo restores the previous state. Entering the Pose editor itself preserves source clips. Position, Rotation, Scale, drawn paths and their manual correction keys remain available above the body pose.

The Poses library can also **save the current body pose** from a selected figure, including a frame sampled from mocap. Saving a preset leaves the figure's existing animation intact. The saved preset can then be applied to another figure as a static pose. Custom presets are stored locally, and a project's applied body pose is embedded in the `.previs` file, so opening a static figure does not require its original motion source or the creator's preset library. **Reset pose** in the library restores the default standing body; if source clips are present, they continue playing.

The self-contained `samples/static-poses.goprevis` example includes a seated figure and chair, floor sitting, kneeling and lying figures. It contains no motion clips or external asset dependencies.

Seating presets are prepared around practical blocking proportions. Match the figure's placement to the actual chair, stool or floor; smaller body variants scale the pose as well. Use Place on object to position a seated pose on the chosen support, then use the manual pose editor below to adjust individual limbs. Existing animal animations retain their own rig compatibility.

## Keyed body corrections above motion

Select a prepared human and choose **Pose** in the viewport toolbar, or **Edit body pose** in its properties. Existing mocap clips, offsets, blends and speed stay active. Entering the editor does not freeze or replace the animation.

Grab a hand or foot and drag to solve its connected limb. Drag the head or another joint to rotate it. Hold **Shift before grabbing** to temporarily exchange Move and Rotate: hands/feet can rotate at the wrist/ankle, and intermediate joints can move. **W/E** choose Move/Rotate explicitly. The operation is latched at mouse-down until release. **Alt** gives a finer drag; **Ctrl** snaps. Precise values are available in a collapsed section.

Dragging an elbow runs IK **upward** through its shoulder chain. The forearm and hand retain their local poses and follow the elbow; they are not held at their old world positions. A moved knee similarly turns the hip connection and carries its shin and foot with it while the pelvis remains stable. Bone lengths remain fixed. When moving the pelvis itself, **Keep feet in place** can pin both feet within the legs' reachable range.

**Every body edit writes correction keys at the current playhead.** Move to a later frame and turn the head or lift an arm to animate that correction over the continuing source motion. A first edit later in the shot adds an identity correction at time zero, so the source starts unchanged and transitions into the edited pose. Rotation corrections use normalized local quaternions; root/pelvis corrections use local XYZ offsets.

**Key joint** captures the selected joint correction. **Key pose**, or **K while posing**, captures the current pose corrections. On the timeline, expand the figure's **Pose corrections** group to see its keyed joints and root offset. Each joint diamond stores the local rotation together; the root diamond stores XYZ together. Drag diamonds to retime; right-click removes a key. These corrections are separate from motion clips and object Transform keys.

The blend order is **blended mocap or static base → local pose corrections → path and final object transforms**. Path heading is derived from the uncorrected blended source, so a keyed manual pelvis turn remains visible rather than being cancelled by path alignment. Scrubbing and reverse playback reevaluate from the source rather than accumulating earlier corrections.

Enter a name and use **Save to My poses** to store the currently visible corrected body as a reusable static library item. Saving does not replace the scene's mocap. The preset retains intentional body offsets and local joint rotations, while separate scene-object placement and proportions remain with the target figure. **Reset edits** restores the correction layer from the start of the editing session; **Done** leaves its keys active.

`samples/manual-adjusted-pose.goprevis` contains a fitted figure and imported chair. For a specific seat, use Place on object or Arrange, then adjust pelvis and limbs in Pose. Placement preserves the body pose; animation foot-contact solving is not provided.

## Arrange motion, paths and corrections

The evaluation order is fixed:

**Blend source motion → apply keyed body-pose corrections → apply path travel/orientation and final object transform corrections.**

Mocap or native skeletal sources blend before the final object transform. Path heading is derived from the final blended pose. Static manual rotation and animated rotation corrections remain additive while the actor follows a path, including throughout a crossfade. Path translation is applied once: horizontal source root displacement is suppressed for supported path-driven tracks.

### Set, Animate and Cut

`GoPrevisWorkspaces.cs` holds the workspaces. `ApplyWorkspacePreset` changes them and `ArrangeWorkspace` is the one place that decides which panels a workspace shows, so a new panel is added there. Set hides the time axis and shows `TimeStripView`; commands whose result is on the time axis call `ShowTimeline`. Tests that need the axis start in Animate, see the top of `TryRunTestArguments`. `FillViewMenu`, `FillAddMenu` and `BuildExportMenu` fill every menu of that name. The picture (`GoPrevisCameraMonitor.cs`) is one viewport that `ArrangeCameraMonitor` moves between the corner of the view and the room beside it. It is closed until somebody opens it, and then it is not drawn. `PictureView` says which camera and state it shows: those of the active camera, or in Film those of the shot at the playhead. When a shot has another state or changes for its camera, `DrawPictureScene` evaluates that scene for one drawn frame, with the working view held, and puts the working scene back. `GiveKeyToPlace` (`GoPrevisShortcutPlaces.cs`) runs before every other key handler and gives the keyboard to the panel under the mouse; use `Typing` to ask whether text is being written, not the type of the control in focus. `TogglePilot` keeps the working view and gives it back.

### One time axis

Ruler, shots, sounds and the rows of the scene share one time column, one playhead and one zoom; the bar at the bottom moves the time window. A motion, a path, a hand-over or a camera move lies as a bar on the row of its object, with the keys along its lower edge while the row is closed. **Keys** and **Curves** switch the rows. The **Show** menu lists animated things and the selection by default; **Separate track for every motion, path and pose** is the former Clips view.

### Clips

Click a motion clip to open Motion. Drag its body to move it. Drag the **left edge to trim IN**, or the **right edge to trim OUT**. Trimming IN advances the source offset by the removed timeline interval multiplied by clip Speed, while retaining both its timeline OUT and source OUT. Extending the left edge stops at source time zero; IN cannot cross OUT or leave less than one scene frame. Moving the clip body leaves its source IN unchanged. Selected trim handles remain available through an overlapping crossfade. Hover a handle to see its source IN/OUT times. Overlap neighbouring clips to crossfade. Start, Duration, Source offset, Blend in, Speed, Loop source and In-place clip are available for detailed editing. Prepared animals' native clips can also be sequenced and blended within their compatible family. Scene duration can be extended to **600 seconds**.

### Paths

Select an actor, click **Draw path**, then place ground points. **Finish** or Enter applies the curve; Esc restores the previous path. Ctrl snaps points to 0.25 metres. The separate **actor · Path** row shows P1/P2/P3… keys. Drag a key to change arrival time at that point, or edit Arrival time in Path. Path start shifts all arrivals; Travel time rescales them.

Face travel direction can stay enabled while manual Rotation offsets or keys add a turn above the path. With a path enabled, Object Position values are corrections above its evaluated position. They **do not move the curve geometry**. Use Draw / replace to redraw the curve.

## Cameras use the same controls

Camera A/B/C appear in the SCENE list and can be picked through their visible bodies or helper lines. Arrange selects and drags cameras horizontally at their current height, using the same placement interaction as other objects. Hold Shift for constrained XYZ movement, scale and rotation. Existing camera animation channels remain editable.

The **Cameras** library contains the camera list, framing presets and camera movement presets together. **Through camera** pilots the active shot; the project aspect-ratio guide matches the preview. Position, Rotation, Scale and Lens are keyable. The menu of the camera in the corner of the view makes its picture small, large beside the view, or hides it.

### Camera framing presets

The **Cameras** library now begins with **15 illustrated framing cards** and retains all 24 movement cards below. Use its shared filter/search to browse Framing, Basic movements or Aerial movements.

| Framing family | Presets |
| --- | --- |
| Working view and front | Current view, Front medium, Front close-up, Front wide |
| Side and back | Side follow, Side close, Back medium |
| Elevated and low | Top wide, 45° high angle, Low angle, Low wide, Bird's-eye |
| Over shoulder and roll | Over shoulder left, Over shoulder right, Dutch angle |

Select the subject before choosing a framing card. The camera uses that subject's actual world-space dimensions, pose and facing direction rather than a fixed global scene origin; human head, shoulder and pelvis joints refine its portrait and over-shoulder compositions. Smaller figures receive proportionally fitted distances. The chosen subject is remembered while switching camera cards. If no subject is selected, the active view's nearest aimed-at figure is preferred, then another scene object.

**Current view** copies the working camera's position, angle and field of view. Other cards create a static camera base and replace that camera's existing movement keys; Undo restores them. Wide framings fit the whole subject, medium/close framings intentionally crop to their intended region, and over-shoulder views look past the matching shoulder. **Side follow** is a side composition ready for a following move; the framing card itself does not add an actor-tracking constraint. Framing preserves the subject's motion and pose layers.

### Illustrated camera movement presets

The Cameras library includes **24 movement cards**, grouped into **Basic** and **Aerial**. Each card has an original diagram showing the camera, subject, viewing frustum and movement direction. Static shot, tilt, pan, crane, truck, dolly, lens zoom, handheld, reveal, push-through, whip pan and crash zoom are available alongside orbit, ascending/descending orbit, aerial establishing, dive and pull-away moves.

A movement preset starts from the camera's current composition and focal length and writes editable camera keys from **frame 0 through the scene duration**. Applying one replaces that camera's movement keys; Undo restores the previous movement. Other cameras keep their own animation. When a selected subject is available, it supplies the composition target; the preset does not create an automatic actor-tracking constraint. **Zoom** presets animate the lens, while **Dolly** presets translate the camera. Handheld movement is deterministic so scrubbing and export reproduce it.


## Compact desktop layout

The interface responds to available window space rather than stretching a tablet-sized canvas across the monitor. Side docks and the timeline are resizable. File/Edit menus hold secondary actions, and the Finish control appears only while drawing.

Layout measurements are in **logical UI pixels**. At 2560 × 1440 the checked header is 35 px high, the play button is 31 px, and the 3D viewport is 1967 × 1136 with default docks. OS DPI remains respected; a 3840-pixel physical width at 150% scale corresponds to a 2560-pixel logical width. Growing the window enlarges the work area rather than every button.

## Precise numeric fields

The arrow area of a numeric field is also a vertical scrub control: **click for one small step, or hold and drag up/down**. Up increases the value and down decreases it at a constant sensitivity; horizontal travel does not accelerate it. The arrow steps are **0.1 m for position**, **1 degree for rotation** and **0.1 for scale**. With the text cursor in the number, the arrows, the wheel and Up/Down change the digit behind the cursor instead (`PrecisionSpinBox.StepDigit`). Values remain rounded to that field's step. **Alt** gives a finer drag, and **Escape** cancels the current scrub.

A continuous numeric scrub creates one Undo action. After reaching a minimum or maximum, dragging the other way works immediately; excess mouse travel is not accumulated beyond the bound. Right-clicking the arrow area does not jump to the minimum or maximum. Direct text and expression entry remain available in the main text area.

## Save, reopen and export

Save creates a **version 14 .goprevis** project and neighbouring .assets folder containing used sources. Keep both together when moving a project. It preserves embedded static body poses and keyed additive pose corrections, motion tracks, paths and path keys, final transform channels, camera channels/lenses and live constraints, active camera, scene display settings, per-object colors/labels, lighting, interpolation curves, native poses and project setup. Every camera’s original image/video source is bundled under a separate safe content-addressed filename in the neighbouring assets folder; decoded preview frames are disposable cache data. Scenes of versions 1 to 13 are accepted on opening. Version 7 projects migrate their former global reference to the saved active camera. Other cameras start without a reference. Legacy .previs projects remain accepted without renaming; their project data and neighbouring assets retain their existing layout. Format 10 introduced repaired native-foot hierarchy snapshots. Format 11 adds independent light objects and their properties; format 12 adds native procedural camera motion; format 13 adds independent camera aim paths and live linked lines. Shots, sounds and the lens settings of a camera (sensor, depth of field, shift) are additions to format 14: an earlier release opens such a project, leaves them out and drops them when it saves; it cannot open a project with a fractional frame rate. Earlier releases reject newer schemas instead of silently discarding those fields. Overwriting an existing project keeps the previous JSON as .goprevis.bak.

### Shots, the cut and its exports

**Cut** in the header (Ctrl+3) shows only what the cut needs. On the left are the cameras as pictures taken at the playhead, those of the film first, then folders and groups made from names; in the middle the film through its cameras; on the right the name, camera, scene state, times, place and notes of the current shot; below the ruler, a tall Picture lane and the sounds. A click on a camera looks through it, **C** cuts to it at the playhead, a double-click or a drag onto a shot uses it there. Space plays the film and `[` `]` jump between cuts. **Look around** leaves the camera, **+ From view** makes a camera there. **Animate this shot** opens Animate on the part of the scene the shot films, with its camera selected. Leaving Cut returns the working view, panels and selection. The workspace shows the same shots as the lane below and changes nothing in the project format.

The shots have the first lane of the time axis; **Show > Shots of the film** hides or shows it, and **Edit in Cut** opens the workspace that adds, cuts and orders shots. A shot is a camera and a part of the scene. Every shot lies over the part of the scene it films, with its place in the film in front of its name; shots of the same moment stand below each other. Drag a shot to film another part of the scene, drag its edge to trim it, and use **Earlier / Later in the film** in the right-click menu to change the order. **Play film** plays the cut, each shot through its own camera, and leaves the active camera as it was.

**Export ⌄ > All shots and the cut…** writes every shot into its own folder and next to them a video of each shot, `cut.mp4` for the whole cut and `cut.edl`, a CMX 3600 edit list for DaVinci Resolve, Premiere Pro or Avid. **Storyboard PDF…** in the same menu makes a document with a picture, lens, length and notes of each shot, and a second picture where the camera moves.

### Lens and focus

**Lens & focus** in the camera's properties has everything that depends on the optics. All values can have keys.

- **Sensor** is the width of the recorded picture. Together with the focal length it gives the angle of view. Presets cover common cinema cameras.
- **Shift** moves the picture without turning the camera, so verticals stay vertical. The numbers are those of Blender: 1 is one picture width, positive values show more on the right and above.
- **Depth of field** blurs the preview, camera view and colour exports according to the aperture, focal length, sensor and focus distance. The focus can stay on an object. Depth, normal, mask and pose passes stay sharp.

A static or animated glTF has no place for a shifted lens; the values travel in its extras and the `.blend` export sets them on the Blender camera.

### Sound

**File > Import sound…** puts a sound on the time axis at the playhead. Any format FFmpeg reads works, including the sound of a video. Drag a sound to move it, drag its edges to trim it, double-click it for volume, and right-click it to mute, cut, repeat or remove it. It is heard during playback, also in an In/Out loop and in the cut.

`color.mp4` and `cut.mp4` contain the mix. Exports without a colour video get `sound.wav`, and a cut also `cut.wav`. A missing or unreadable file does not stop an export: the summary, the status line and `soundProblems` in the manifest name it. Decoded samples are kept in the program's cache folder and made again when needed.

### Export a complete shot

Choose **Export > Shot…** and confirm the active camera shown in the dialog. Export uses the **whole scene range**, sampled from time zero to the end of the shot with an end-exclusive frame interval. For example, an 8-second shot at 24 fps produces 192 frames at times 0 through 7.95833 seconds, and an 8-second video.

Choose **MP4 + PNG sequences**, **MP4 videos**, or **PNG sequences**; use the project resolution or half/double size at the same aspect ratio and choose the frame rate. Project fps is selected initially, including 12/15/24/25/30 fps. Color, Depth and Pose can be selected independently. A uniquely named output folder preserves earlier exports. The export dialog reports progress and offers cancellation. After success, failure or cancellation, the application restores the working time, selection, playback state and original scene materials.

All selected passes use the **same evaluated frame time, active-camera transform and lens**. This includes mocap blends, keyed body corrections, paths, final object transforms, native animation, camera/lens keys and live Follow / Look at evaluation. Editor grid, joint/transform handles, paths, camera helpers and selection outlines are excluded.

| Output | Files and interpretation |
| --- | --- |
| Color | `color/000000.png`… and/or `color.mp4`; the active camera's rendered scene |
| Depth | `depth/000000.png`… and/or `depth.mp4`; actual rendered surface depth, with white at the configured near distance and black at the far distance or background |
| Pose | `pose/000000.png`… and/or `pose.mp4`; colored rig guidance over black, plus per-frame `pose/000000.json`… annotations |
| Manifest | `manifest.json`; camera identity, settings, exact frame times, pass encoding, frame count, completion status and encoded-video metadata |

**Depth** is an equal-channel **RGB8 linear camera-Z** map, rather than radial distance or inverse depth. The configurable Depth range is recorded in metres. Interior surface values follow `gray = clamp((far - cameraZ) / (far - near), 0, 1)`; background is black. The normalization range is separate from the camera clipping planes. PNG is the lossless control-map master; MP4 uses lossy H.264/YUV420 encoding and may change edge colors or depth byte values.

For **Pose**, choose **Human body · COCO-18** for prepared humanoids, or **All scene rigs · humans + animals** to include animals under their actual native bone names and parent topology. Native animals are **not** relabelled as human COCO joints. The mixed rig map is intended for workflows that can interpret its native topology; it is not a standard human OpenPose map. Human nose, eye and ear anchors are geometric proxies derived from the head rig, not captured facial landmarks. Fingers are not supplied. Per-frame JSON records pixel, normalized and world coordinates, camera-axis depth, visibility/confidence and inferred-landmark flags. Occlusion uses the matching depth render with a documented body/quantization tolerance.

MP4-only export removes its temporary PNG cache after encoding but retains pose JSON. PNG-only export creates no MP4 files. Cancellation records a `cancelled` manifest for any completed frames rather than marking an incomplete shot as successful. Encoding uses the separately bundled FFmpeg tools; no system installation or network access is needed during export. The tool provenance and license are recorded in [LICENSES/FFMPEG-NOTICE.md](LICENSES/FFMPEG-NOTICE.md).

**Shot content (0.20.0).** `manifest.json` also carries `shot` (schema 1): the document as exported — every object with its id, name, kind, actor family, library model, sketch colour (`color`, RGB 0–1, null for authored materials), motion clips with start/end, loop, speed and whether they are automatic, its timed path (start/end in scene seconds), whether transform keys move it, a linked line (`link`, from/to), its static pose, and `inFrame`: the spans in which its bounds reach into the exported camera's frame (measured during rendering at each frame; a mocap figure is centred on its hips) — and every camera with its lens and lens keys, procedural movement (orbit/path with target, sweep, radius, heights, easing, aim path), live Follow / Look at targets and whether it is keyed; `exportedCameraId` names the rendered one. A cancelled export records the spans of the frames it completed.

**→ Vividia (0.20.0).** When Vividia or Vividia Pro is on the same computer, the *Shot exported* window offers **→ Vividia** / **→ Vividia Pro**. Vividia writes `vividia-app.json` into its data folder (`%LOCALAPPDATA%\com.vividia.desktop` / `com.vividia.pro`) at every start; GoPrevis starts that program with `--goprevis <export folder>`. A running Vividia takes the folder from the second launch, one that is not running starts and takes it, and imports the colour, depth and pose passes with the manifest's camera and shot content. The button is absent when no Vividia is found; a launch failure is reported.

The existing **Export frame** action remains available for a clean **PNG at the project resolution from the active camera** with JSON shot data.

Mask, depth and normal passes contain exact values: every pixel of an object has exactly the colour of its legend entry. Masks and depth are rendered without antialiasing, because blended edge pixels would belong to no object and to no distance. The dialog and `render_batch` assign the same colours; lights and Nulls take none.

**Save** during an export or while AI Director works is carried out as soon as the operation ends.

## Navigation and lighting

- Arrange: click to select, drag the object or its box while preserving its height. Hold Shift for XYZ move/scale/rotation handles, including height. Ctrl snaps movement.
- RMB orbits; RMB + WASD/QE flies, with Shift for faster travel.
- MMB pans; **Alt + MMB drag zooms** without a mouse wheel. Drag up to move closer and down to move farther away. Wheel zoom also remains available; F frames selection.
- In Pose: **Shift** temporarily swaps Move/Rotate; **W/E** choose Move/Rotate explicitly. **Alt** is fine adjustment.
- Space plays/pauses. K captures pose corrections in Pose mode, or the selected object transform in Arrange.
- Ctrl+S/O saves/opens. Ctrl+D duplicates. Ctrl+Z undoes. Ctrl+Shift+Z or Ctrl+Y redoes. The header also has visible Undo and Redo buttons, disabled when their history is empty. Delete removes selection.
- Draw path uses LMB points, Enter to finish and Esc to cancel.

The scene and library previews use neutral hemisphere illumination, with **no directional light enabled by default**. The Objects library includes a fixed **Studio key light** switch and **+ Point light / + Directional light** controls. The project saves that choice.

## Current limits

- The recorded library is a curated CMU subset, not the complete database. Source quality and take lengths vary; no motion cleanup or seamless looping is implied.
- Humanoid BVH retargeting uses a fixed 21-bone mannequin. There is no universal animal retargeting, finger animation, automatic animation foot-contact/foot-slip solving, collision avoidance or automatic prop-contact solving.
- Match mocap Speed and path arrival times to the intended gait. Keyed path timing does not itself solve foot contacts.
- Imported FBX/GLB/glTF models preserve their own rigs and embedded clips. Native skeletal sequencing works on supported skeletons; library compatibility is restricted to prepared actor families.
- Use self-contained GLB for portable models. External glTF dependencies are not bundled; saving such a model is refused. FBX may require embedded textures.
- The original Dog blockout model remains a static prop. Husky and Shiba Inu are supplied rigged dogs with native animation cycles.
- Video plates, edge passes and direct AI generation are not implemented. Compatibility with an AI model depends on that model's required control format.
- Windows x64 is the verified development platform. macOS/Linux builds have not been verified.

See VALIDATION.md for the exact checks and final delivery status.

© Petr Sajner 2026. The visible header and native file metadata identify the current application version.
