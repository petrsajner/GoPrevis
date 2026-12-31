# GoPrevis 0.37.1 Alpha — a switch for MCP that works, and one window of settings

- **MCP**: items of Tools shared their numbers. The switch of MCP also opened the preferences, opening the preferences also switched MCP, Copy MCP HTTP URL also opened the Python environment, and the check mark went to the wrong item. The state is now said in words: off, running with the address of this window, or on without a server and why, with Try again now.
- **Tools is gone.** Scene states, Check the set and Continuity checks are in the menu Scene. Settings (Ctrl+,) has the pages Mouse & view, AI agents (MCP), AI Director, and Blender & Python. A change holds at once. Whether time is shown as a timecode or as frames is remembered.
- `--settings-test`, new, 40 checks: no menu has two items with one number, every item of Scene opens its own window and changes no setting, MCP starts, answers at /health, stops, follows another window and says when all its ports are taken. Passed after the change they concern: `--workspaces-test` 56, `--cut-test` 63 without the messages about a drag preview, `--mcp-endpoint-test` 36, `--credential-isolation-test` 9, `--python-environment-test`.
- The format of projects stays 14.

# GoPrevis 0.37.0 Alpha — a local model for AI Director, and people on flat soles

- **Local · Marvin** in AI Director uses the model Marvin runs on the same computer. No key, no cost, no limits. The window shows whether Marvin is ready, loading or off; Thinking is Quick, Thorough or Maximum. A shot waits while Marvin serves another request and pauses when it stops.
- A tool call the model wrote wrongly goes back to it, and asking for the details of a motion answers instead of failing.
- **Soles and heads**: the slope of the foot bone was taken for the pitch of the foot, so feet pointed 7 to 31 degrees down in all human motions. Only the heading is taken from the bone now, in new and in older projects. Corrections made by hand and saved poses stay as they are. The covers of 386 motions were drawn again.
- `--marvin-test`, new, 22 checks against a stand-in for Marvin. `--feet-test`, new, 4 checks over 92 motions: soles have the pitch of the recording. Passed after the change they concern: `--ai-model-picker-test`, `--ai-reliability-test`, `--sides-test`, `--reach-test`, `--pose-test`, unit tests.
- With a running Marvin (Mistral 5 Nano), before the soles were corrected: a small edit with Quick took 35 s, a new scene of two shots with Thorough 340 s. The same scene with Quick was stopped unfinished after 9 minutes. Other models were not tried. No paid provider was asked.
- The format of projects stays 14.

# GoPrevis 0.36.0 Alpha — a calmer view and controls that follow the mouse

- **The picture is closed** until the button Picture or the key M opens it. **Film** shows the cut while the time is dragged in Set and Animate: every moment through the camera, in the state and with the changes of its shot. The active camera, the selection and the working view stay.
- **The graph moves freely in time and value**: wheel both, Alt+wheel time, Ctrl+wheel values, middle button pans, Alt+middle button zooms each way, the numbers on the left stretch the values. F frames the selected keys in time and value, or the shown curves; Shift+F the whole shot. Pasting keys no longer throws away the detail one works in, and clicking a key no longer moves the graph.
- **Shortcuts belong to the panel under the mouse.** Delete over the timeline never removes the object. Letters work again after Enter in a field, and over another panel a letter finishes the number. Ctrl+S saves while a field has the cursor.
- **Numbers**: the wheel and Up/Down change the digit behind the text cursor. Arrows without the cursor go by 0.1 m and 1°, not by thousandths.
- `set_workspace` takes `pictureSource`. No provider was asked.
- `--controls-test`, new, 71 checks with mouse and key events. Adapted and passed: `--workspaces-test`, `--cut-test`, `--agent-cut-test`, `--timeline-workflow-test`, `--property-animation-test`, `--project-setup-test`. Passed unchanged: `--ux-clickthrough`, `--time-axis-test`, `--interaction-test`, `--animation-editing-test`, `--film-camera-test`, `--library-browser-test`.
- The format of projects stays 14.

# GoPrevis 0.35.0 Alpha — Set, Animate and Cut, and one place for every button

- **Set, Animate and Cut** in the middle of the header, also with Ctrl+1, Ctrl+2 and Ctrl+3, take the place of the menu with Layout, Animate, Camera and Cut. Set has time as a slim strip; Animate opens the time axis and leaves the panels, the selection and the view where they were. The former names still work in `set_workspace`.
- **The active camera** with its lens, key and picture is in the corner of the 3D view, or large beside it, and no longer above the properties of an object that has nothing to do with it.
- **Doubled controls are gone**: one way through the camera and one back, one View menu and one Add menu that open from two places, one Export menu. The rail on the left, the buttons for shots in Animate, the frame rate beside the transport and the pills under the compass were removed; what they did is in these menus, in Cut, in the library and in Project setup.
- The working view returns exactly where it was after looking through a camera. Before, it was reset.
- `--workspaces-test`, new, 55 checks with mouse and key events: the three workspaces, the strip of time, the camera picture in three sizes and three formats, menus that must be the same, buttons that must be there once, and three window sizes.
- `set_workspace` takes `cameraPicture`; agents read about the workspaces in the program guide. No provider was asked.
- Passed after the change: `--cut-test`, `--agent-cut-test`, `--time-axis-test`, `--scene-tree-test`, `--library-browser-test`, `--simple-ui-test`, `--ux-clickthrough`, `--project-setup-test`, `--project-files-test`, `--film-camera-test`, `--features-test`, `--interaction-test`, `--shots-test`, `--sound-test`, `--timeline-workflow-test`, `--animation-editing-test`, `--property-animation-test`, `--editor-refinements-test`, `--scene-settings-test`, `--history-test`, `--camera-reference-test`, `--camera-tracking-test`, `--states-test` and `--mcp-endpoint-test`. Those that work on the time axis now start in Animate.
- On a copy of a production project with 107 cameras a step of the playhead takes 37 to 45 ms in Set, 48 ms in Animate and 39 ms in Cut.
- The format of projects stays 14.

# GoPrevis 0.35.0 Alpha — the Cut workspace, and the cut in the hands of agents

- **Cut** is a workspace for the film: cameras as pictures, the film through them, the properties of the current shot, and only shots and sounds below. No function was taken out of the other workspaces.
- `--cut-test`, new, 63 checks with mouse and key events: looking through cameras and cutting to them, using, dragging and searching cameras, typing with one Undo for a visit to a field, trimming, playing the film, the way to Animate and back, two window sizes. Dropping a camera was checked by calls and not by the mouse, because Godot takes the place of a drop from the real mouse.
- **Agents change single shots** with `add_shot`, `edit_shot`, `split_shot` and `remove_shot`; before they could only replace the whole list. New tools: `preview_cut`, `set_workspace`, `export_cut`. `preview_frame` and the jobs of `render_batch` take a `shotId`. A batch is no longer limited to 256 jobs.
- **AI Director writes and changes the cut**: a plan has `shots`, null keeps them. Its rehearsal shows every shot through its own camera, and the review reports a shot that loses its camera, reaches past the scene or continues without a visible cut.
- `--agent-cut-test`, new, 45 checks: the tools through the entry that clients use, with the exported film, storyboard, edit list and a batch; AI Director plans as JSON. No provider was asked, so how well a model uses the shots was not tried.
- `--shots-test`, `--sound-test`, `--time-axis-test`, `--simple-ui-test`, `--ai-test`, `--ai-grouping-test`, `--anka-mcp-test`, `--mcp-endpoint-test` and `--mcp-busy-test` passed.
- On a copy of a production project with 107 cameras a step of the playhead takes 36 ms in Cut and 39 ms in Layout, the film plays at 28 frames per second, Cut opens in 0.35 s the first time and pictures of 12 cameras are drawn in 0.5 s.
- The format of projects stays 14.

# GoPrevis 0.35.0 Alpha — depth, masks and pose with shadows of point lights

- **Depth pictures and object masks could be black, and pose showed joints that are behind something, where a point light casts shadows.** The view that draws these passes had no shadow atlas, and the engine then draws every mesh black, also with materials that take no light. Colour, normals and directional lights were right.
- In exports and `render_batch` since 0.33.0, in the pixel coverage of `query_visibility` since 0.32.0. The atlas is now set in the one place all of them go through.
- `render_batch` writes `dataPassVersion` to its manifest. `find_outdated_renders` names data passes of older manifests when the scene has a point light with shadows, and `skipCompleted` renders those jobs again.
- `--editor-refinements-test` passes again, 59 checks: normals, masks, 8- and 16-bit depth and pose with 1 and 60 shadows are the same files as without shadows, and the same through the tools of agents, with a batch of an older version. With the fix taken out the check for 60 shadows failed on masks, depth and pose.
- `--anka-mcp-test`, `--continuity-test` and `--shot-export-test` passed.
- On a copy of a production project depth and masks of 24 cameras were compared with and without the fix: all are the same, so its pictures were not affected. Why its one light with shadows does not cause the fault was not looked into.
- The message "Index sampler = 0 is out of bounds" when that project opens has another cause; it is still there.

# GoPrevis 0.35.0 Alpha — one time axis

- **Shots, sounds, motions and keys share one axis**: one ruler, one playhead and one zoom. Shots lie over the part of the scene they film instead of one after another; their order in the film is a number, changed in the right-click menu or in the shot's details. Motions, paths, hand-overs and camera moves are bars on the rows of their objects.
- The rows list what moves and the selected object; the **Show** menu has the rest, also the former Clips view. A click in the timeline and Undo leave the rows where they are.
- `--time-axis-test`, new, 112 checks with mouse events sent to the window: the same moment at the same place in every lane over keys, curves and separate tracks, zoomed, after opening a project and in three window sizes; ruler, In/Out, trimming and sliding of shots, sounds, a motion and a key on the same row, retiming, the rows shown, search, pasting a motion, Undo.
- Found by it and corrected: a dragged motion followed the real mouse instead of the event, Undo opened the row of the selected object, and the head of the playhead in the ruler stayed behind.
- `--shots-test`, `--sound-test`, `--simple-ui-test`, `--timeline-delete-test`, `--timeline-workflow-test`, `--property-animation-test`, `--animation-editing-test`, `--hand-over-test`, `--interaction-test`, `--history-test`, `--correction-test`, `--animal-pose-test` and `--ux-clickthrough` passed. Checks that described the shot strip, the former toolbar and the Clips lane above the keys were changed to the new layout.
- `--editor-refinements-test` fails, and fails the same way in the commit before this work: with a shadow of a point light the exported depth picture is black. Corrected above.
- On a copy of a production project with 710 objects a step of the playhead takes 45 ms as before; the rows are 99 instead of 824.
- The format of projects stays 14 and is not touched.

# GoPrevis 0.35.0 Alpha — the scene tree

- **Sections and folders.** The tree lists Cameras, Characters, Set & props and Lights. Folders can be in one another and in any section, hide and lock what is in them and move nothing. **Sort into folders by name** makes them from names that begin alike.
- **The tree stays in view** next to an open library. Under 1450 px there is room for one of them.
- `--scene-tree-test`, new, 50 checks with pictures: sorting, Undo, selecting and dragging with mouse events, renaming in the row, hiding and locking, search and filters, shot numbers, saving and opening, agents, export of a part, and both docks in a large and a small window. The eye was checked by its signal and not by a click, because Godot asks for the position of the real mouse.
- On a copy of a production project with 710 objects and 107 cameras sorting put 659 items into 72 folders in 0.24 s; the tree is rebuilt in about 30 ms.
- `--ux-clickthrough`, `--features-test` and `--library-browser-test` passed. Two checks of the first and one of the second expected the library in the place of the tree and were changed: with the tree and the library open the 3D view has at least 48 % of a 1920 px window, with the library closed at least 60 %.
- The format of projects stays 14. Older versions open these files, show no folders and drop them when they save.

# GoPrevis 0.34.6 Alpha — left and right of people, the elbow at the chest

- **New people have their left on their left.** The bones named Left were on the right side of the figure and recordings were reflected to match, so a right-handed movement looked left-handed and the pose export named the joints the wrong way round. New figures play recordings with the sides they were recorded with. Over-shoulder cameras stand behind the shoulder in their name, also for objects without shoulders.
- **People of older projects stay as they were.** A figure without the new mark in its file keeps its old sides, and saving does not add the mark. 54 frames of nine older projects rendered in 0.34.5 and now: 48 are the same to the pixel; for the others the installed 0.34.5 also differs between two runs, and in repeated runs both versions gave a picture in common for each.
- Library poses, saved poses, saved animations and **Copy pose** move the same hand on a figure of either kind. Pictures of human motions and poses in the library are turned over when shown. `get_scene` marks older figures with `swappedSides`.
- **The elbow** stays in front of the shoulder and out of the torso when the hand is close to the chest; the turn of the hand is chosen with regard to the torso as well.
- `--sides-test`, new, 24 checks: 49 library motions at four times and 118 poses are mirror images of what they were, a file whose own sides are swapped, poses and animations between both kinds, saving, copying, Undo, AI Director, agents, the pose export, cameras, and the arm for fingertips on a grid in front of the chest and a mug held at five places.
- `--reach-test`, `--hand-over-test`, `--pose-test`, `--manual-pose-test`, `--correction-test`, `--shot-export-test`, `--scene-settings-test`, `--library-browser-test`, `--ai-test`, `--ai-grouping-test`, `--agent-construction-test` and `tests/sdk/live.py` passed. `--hand-over-test` failed at first: it allowed 5 cm of movement in a frame in which the hand itself now moves 5.8 cm; the limit is the movement of the hand now.
- Not run: another paid request to a provider.

# Development after 0.34.5 — a second paid run of AI Director

- The same request, model and limit as before 0.34.5 (`--ai-grouping-live-test`, Gemini 4 Neon), now with reaches: 14 provider requests instead of 24, 0.63 instead of 1.98 million input tokens, three drafts instead of nine, 0.79 instead of 1.70 USD. One run each; the first one also came before two corrections it led to (`inspect_view` with `cameraId`, the summary), so not all of the difference is due to reaches.
- The person grasps the mug at 2 s and holds it at the chest to the end. The model wrote two reaches and no arm rotations.
- Found, corrected above: with the hand close to the chest and near the middle of the body the elbow goes behind the torso. The third draft was made to avoid it.
- Found, corrected above: **left and right of prepared people were swapped.** A figure faces −Z, but its bones named Left are at +X, which is its right side; a figure facing the camera reaches with its left arm when told `RightHand`. Recordings that face +Z are reflected to match, so a right-handed movement is seen as left-handed, and the pose export names the joints by these bones.

# GoPrevis 0.34.5 Alpha — reach for an object

- One request with Gemini 4 Neon (`--ai-grouping-live-test`): a gazebo as a group with a dome, a finial that follows its top and four columns, a table, and a person who takes a mug at 2 s. All of it was made with the new fields: the finial goes from 3.7 to 4.3 m with a dome 0.6 m higher, and the mug keeps its distance from the hand from 2 s on. 24 provider requests, about 1.70 USD.
- The scene stood after the first of nine drafts. Seven corrected the arm so that the hand reaches the mug: poses are only given as rotations of bones, and there is no way to say where the hand should be.
- **Reach**, new because of that run: a hand comes to an object or a place at a time, and the shoulder, elbow, wrist and torso follow. In the Pose panel (**Reach for…** and a click), as `reach` for agents, `editor.reach` in the SDK and `reaches` in plans of AI Director, which is told what each hand reached. It extends the solver that dragging a hand in the viewport already used, and writes ordinary pose keys.
- `--reach-test`, new, 37 checks with pictures: grasping a cup, drinking with the cup upright and putting it down (within 5 mm), return to the own motion, Undo, saving and opening; a walking figure whose hand stays on a moving ball within 5 mm, also with curves of the graph editor; a surface, places too far and behind, the click in the panel, and a plan as JSON. `--hand-over-test`, `--ai-grouping-test`, `--ai-test` and `tests/sdk/live.py` passed.
- Not run: another paid request, so how much a plan with a reach saves has not been measured. Reaches are for people; animals keep dragging of joints. The torso leans from the waist, the hips do not move.
- `inspect_view` ignores `cameraId` outside `reverse_camera` instead of refusing it, and the summary of a plan describes the complete shot. `--ai-test` and `--agent-construction-test` passed.

# GoPrevis 0.34.4 Alpha — AI Director with groups, domes and hand-overs

Verified on Windows x64 from source, with the tests of these corrections and of the parts they touch.

- **`set_item` with `parent`** and `copy_object` into another group measure the shown scene when something moves in time. A part leaves a moving group, or goes into one that moves, is turned and scaled, and stays where it stands at the playhead; its own keys go on from there. Taking a part with keys out by hand kept its place only without keys and does now as well. Compared at four times for a still part, one with keys, a dome and what follows it.
- **AI Director** releases what a removed object holds through a hand-over, as deleting by hand does. Its preview takes the same way.
- **AI Director works with groups, domes, follows and hand-overs.** Plans have `parentId`, `assetId="group"`, `copyObjectId`, `shape`, `follows` and `handOvers`; what is measured in the scene goes through the operations of agents. The model is told of values, follows, hand-overs, states and their changes, shots and sounds; shots, sounds and states it does not edit.
- **Edits that silently did nothing** now work or are explained: the place of an object in a group or in a hand, `placeOnId` for an object of a group, a new place and keys for an object animated in the editor, a key on an unknown or followed value. A new scene no longer keeps the states and shots of the old one; Undo returns them.
- `--ai-grouping-test`, new, 46 checks with plans as JSON; `--follow-test`, now 272 checks; `--hand-over-test`, `--agent-construction-test`, `--ai-test`, `--ai-reliability-test`, `--ai-semantic-test` and `tests/sdk/live.py` passed.
- Not run: a paid request to a provider. How well the models use the new fields has not been measured.

# GoPrevis 0.34.3 Alpha — places at the playhead (GP-021)

Verified on Windows x64 from source, with the tests of this correction and of the edits of agents only.

- **The object stays where it is at the playhead.** With a dome moved by keys, `remove_item`, `unfollow_point` and `replace_model` of an agent, a removal by AI Director and another model in the editor wrote the place without keys: at 1 s the finial fell from 6.99 to 6.69 m. They now measure the shown scene, also after earlier operations of the same batch, and `dryRun` names the same value. **Disconnect** in Properties was right before.
- **Following in place of keys** without an offset keeps the present place too: +0.26 m at 1 s, where it was −0.04 m.
- Measured on copies of the two reported projects at 0, 0.5, 1 and 1.37 s: no movement, other axes unchanged at six times, the same after saving and opening, and Undo restores the whole movement. `--follow-test`, now 203 checks, repeats it with a source that also turns.
- **Removing a group that moves in time.** `remove_item` put the parts where they stand without keys: at 1 s a box fell from 2 to 0 m. Parts, and objects the group holds through a hand-over, now stay where they stand at the playhead, as when the group is deleted by hand; a part with keys of its own goes on moving from there, which deleting by hand did not keep either. AI Director keeps the parts as well. The three ways are compared at four times with Undo, `--hand-over-test`, `--agent-construction-test` and `tests/sdk/live.py` passed.

# GoPrevis 0.34.2 Alpha — objects that follow a point (GP-021)

Verified on Windows x64 from source, with the tests of this change and of the parts it touches.

- **The acceptance table** on a copy of the pavilion of scene S3, world Y in metres. Connecting at 1.50 m moves nothing and gives the offset −0.04 m. All values are within 1 mm, also after saving and opening, in `sample_scene` and after running the generator again; the preview and `render_batch` show the same picture. With the roof 1 m higher both parts are 1 m higher.

| Dome height | Dome base | Dome top | Finial foot | Finial top |
|---|---:|---:|---:|---:|
| 1.50 | 4.880 | 6.380 | 6.340 | 6.944 |
| 1.85 | 4.880 | 6.730 | 6.690 | 7.294 |

- **In Properties**, `--follow-test` with the same measures: 64 checks of connecting, dragging, typing, one Undo and Redo, ribs, offset, gizmo, keys, moving source, turned and scaled parent, copies, circles, conflicts, an exported part of the scene, disconnecting, and the warnings before deleting or converting the source.
- **The SDK**: `tests/sdk/live.py`, now 85 checks. A second run writes nothing, a renamed dome stays connected, and an offset or a disconnection made by hand stays.
- **Position and rotation of an object in a group.** Properties show and take them inside the group. Before, a typed value was taken as a place in the world, so an object in a group away from the origin jumped.

# GoPrevis 0.34.1 Alpha — independent copies and commands of agents

Verified on Windows x64 from source, with the tests of the two corrections only.

- **An independent copy in a repeated build.** A column marked with its own model, the third or the first one, keeps its geometry, ID and mark when the script changes the shape of all columns; the result names it with `own model` and the next run writes nothing. The same holds for the numbers of a dome. `tests/sdk/live.py`, now 79 checks.
- **"The editor is busy" with nobody at it.** A tooltip under a resting mouse counted as an open window and stopped every command until the mouse moved: 98 of 196 calls in 25 seconds. Neither a tooltip nor a field that only kept the focus after Enter stops a command now, and the message says what does. `--mcp-busy-test`.

# GoPrevis 0.34.0 Alpha — modelling sets in GoPrevis (GP-015 to GP-020)

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source. Guide: [Model a set with Python](docs/PYTHON-SDK.md).

- **GP-015, the SDK.** `tests/sdk/live.py` makes 67 checks against a running editor: a second run writes nothing, one Undo takes a set back, another project stays the same byte for byte, a change by somebody else between two batches is kept, and everything holds after saving, opening again and saving a copy. It also runs every example of the guide that needs an editor.
- **GP-016, shapes.** `tests/sdk/test_shapes.py` checks every shape for closed, outward faces, volume and dimensions, invalid input with a message that names the value, the remaining examples of the guide and its table of arguments.
- **GP-017, smooth and sharp.** `--agent-construction-test` reads the normals back from the finished models. A side-lit test scene has the same pixels in the editor, after opening again and in an exported selection. In `render_batch` 0.3 % of the pixels differ, at anti-aliased edges.
- **GP-018, groups and later changes.** The sample pavilion is moved as a whole, a camera, the color of one curtain and the table are changed by hand, then the dome is raised by 35 cm. Two parts are written; the lower ring, IDs, keys, paths, states and the manual changes stay, also after opening the project. One column and all shared columns are changed and taken back with Undo.
- **GP-019, checks.** On copies of the two reference projects only the paving in the plane of the ground at 0 m is reported, with name, ID, height and a ground height that helps; the project with the ground at −0.755 m and a hidden ground give no warning. Feet on the ground pass. Unit tests check overlaps, contacts, distances, parts in the air, obstacles and the width and headroom of a way against measured boxes. Ground, meshes and support of 53 parts take 0.5 s, all overlaps 4.3 s.
- **GP-020, the dome in Properties.** `--agent-construction-test` changes the height like a mouse drag: only the picture changes until the button is released, then one Undo step has the value and the model. Saved and opened, an agent reads the new height. Converted to an ordinary model the dome looks the same and keeps its pivot, ID and group. A project without values and a shape of a newer version show the saved model.
- **Comparison with plain MCP.** In three runs each, the median time from the assignment to a checked pavilion is 171 s with the SDK and 196 s with the MCP of 0.33.1; see [the measurement](docs/research/PAVILION-MEASUREMENT.md).

Differences from the request: after a change by somebody else between two batches the SDK compares the scene again and goes on instead of stopping, because nothing made by hand is overwritten. Limits are listed in the guide.

All 244 unit tests, 15 tests of the SDK and 66 runs of the integration suites passed, headless and in a window.

# GoPrevis 0.33.1 Alpha — exact frame times and shadows of distant buildings (GP-013, GP-014)

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source, on a copy of scene 7 of the Anka film (730 objects, 12 fps).

- **GP-013.** `find_outdated_renders` on the original 0.33.0 manifest reports 0 of 333 pictures; it was 18 without a change in the scene. Manifests now keep the exact time of a frame. A key counts as reached within a millionth of a second, so 49/12, 4 + 1/12 and 4.083333 are the same frame for held values, poses, paths and hand-overs. `--continuity-test` renders 190 pictures with a held jump on every frame at 12, 24 and 23.976 fps, also with the rounded times of 0.33.0, and confirms that a real change marks all of them.
- **GP-014.** A building shades the picture from up to 4,000 m towards the sun; it was 20 m. In B07 and K34 at frame 35 the figure and the pavement are in the shade of the palace, as in the Blender reference. The picture of the cup in K36 stayed as it was. Shadow depth now has 32 bits: with 16 bits this range would break close shots. Rendering 112 pictures took 7.9 s (9.0 s before).
- A light or scene value written with `set_property` is shown at once. Before, it was only stored and appeared after opening the project again.

All 206 unit tests (`GOPREVIS_UNIT_TESTS passed=206 failed=0`) and 66 runs of the integration suites passed, headless and in a window.

Limits: shadows of directional lights fall on surfaces up to 80 m from the camera (60 m for the studio key light). `find_outdated_renders` compares the scene, so it does not mark pictures rendered by 0.33.0 whose shadows change with this version.

# GoPrevis 0.33.0 Alpha — model replacement, scene states and continuity checks (GP-008, GP-009, GP-012)

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source. New suites: `--replace-model-test`, `--states-test` and `--continuity-test` (window and headless); 8 new unit checks.

Production case, on a copy of the two `v52` city projects of the Anka film (632 objects, 98 cameras, 2 GB of models):

- The second project became one state of the first: 29 changes of visibility, models, places, lights and scene brightness. In that state all 632 objects equal the second project in visibility, position, size and light at 0 s and 2 s. Shared scene, state, shared scene, save and open give the first project again without a difference.
- K34: the bell hangs in scene 7 and only the stand remains in scenes 15 and 16. Gate 05 and the house on its roof are gone for 08/K6 and 08/K7 and present from the river. Passage 575 opens for one camera.
- The four curtains were replaced by a file with other node names in another order. The color of one part and a camera moved by hand stayed, and the checks of K01, K02, K07, K36, K48 and K94 gave the same results as before, also after opening again. A file without the coloured part was refused with an explanation; one Undo restored the same project.
- A curtain lowered during one second covers the cup in K36 from frame 23; the check names the frame, the object and the part. After Undo, K07, K36, K48 and K94 pass. The four checks take 10 s for 100 frames.
- The empty set and the action from K36 have the same projection. After a figure moved, only the pictures that show it are reported as out of date; after Undo none.

A ray now skips triangles it cannot meet: 2 ms instead of 83 ms in this scene, with the same hits for 150 random rays. This also speeds up `query_visibility`.

Limits: a state does not hold a camera's own position or lens; fingerprints of pictures leave out shadows of objects outside the picture. Not verified: the comparison with approved paintings, which stays with the film's own tools.

Passed `GOPREVIS_UNIT_TESTS passed=200 failed=0` and 66 runs of the integration suites (window and headless). Not run: paid AI suites, credential isolation, Vividia link, Python environment and release media.

# GoPrevis 0.33.0 Alpha — hand-overs and calculated motion (GP-010)

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source. New suites: `--hand-over-test` (window and headless) and `--blender-test`; 16 new unit checks.

- A prop is taken by a hand, a prop or a moving part, and released, at any frame. At every one of the 240 frames checked it moves as before outside the change, and it keeps its place in the hand within 1 mm.
- A stretched, turning holder does not stretch or turn the prop when it takes or releases it.
- `import_motion` replaces one section and the chosen channels. All other frames, including edits made by hand, stay within 0.1 mm. Centimetres, Z up, first frame 1, 12 fps and w-first quaternions arrive in the right place.
- A time of release changed by hand survives save, reload and the agent's next import.
- Production case: the cup of the Anka film (scene 7, frames 1296–1441 at 12 fps, read from a copy of the `v52` Blender scene). Held by the paw until frame 1369, falling until 1375 and at rest until 1428, it equals Blender at all 146 frames (difference below 1e-6 m and rad). Its lowest point does not move while it rests.
- Twelve objects with 3,456 samples each import in 0.8 s.
- A moved Blender is found again: the search covers unpacked folders in the local application folder and prefers the newest version.
- The seven stones of scene 12 of the same film (360 frames each, one operation) equal Blender in position; their rotation differs by at most 0.04°.
- Not verified: the goblet of scene 42 of the same film.

Passed `GOPREVIS_UNIT_TESTS passed=192 failed=0` and 60 runs of the integration suites (window and headless). Not run: paid AI suites, credential isolation, Vividia link, Python environment and release media.

# GoPrevis 0.33.0 Alpha — shots, simpler timeline, film camera and sound

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source. New suites: `--shots-test`, `--simple-ui-test`, `--film-camera-test` and `--sound-test`; 22 new unit checks.

- Points of a camera with lens shift (26.94 mm, shift 0.146, 2816 × 1584) are rendered within 0.2 pixels of their calculated place.
- The blur of depth of field has the calculated radius (8.7 pixels measured and predicted).
- Sounds in an exported video and in the joined cut begin within 12 ms of their scene time. Heard sound stayed within 0.08 s of the picture during playback, in a loop and over the cuts.
- A finished save or export no longer fails when a virus scanner still reads one of its temporary files.
- The film camera settings open in Blender 5.3.0 Beta as calculated (`--blender-test`): 24 samples of focal length, sensor, shift and focus at 23.976 fps, largest value error 2.5e-8, largest image error 0.00025 pixels.

Passed `GOPREVIS_UNIT_TESTS passed=176 failed=0` and 57 runs of the integration suites (window and headless). Not run: paid AI suites, credential isolation, Vividia link, Python environment and release media.

# GoPrevis 0.33.0 Alpha — reliability

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from source (0 warnings, 0 errors). The new suite `--reliability-test` covers it with 45 checks in a window and 36 headless.

- A project saves after its original files are moved or deleted, and opens without files that are missing or damaged (**File > Missing files…**).
- Saving never replaces a bundled file with different content, so objects that share a file and the `.bak` project keep theirs.
- A failed import leaves the scene and Redo as they were.
- Masks match their legend exactly (42,051 of 42,051 covered pixels for 40 objects; before, colours were up to 7 levels off). Depth and normals use the same correction.
- The camera list follows the opened project, Play at the end starts over, Ctrl+S during an export saves afterwards, and other commands say why they wait.
- Speed and loop of an object without clips are Undo steps, and auto-save notices every edit.

Passed `GOPREVIS_UNIT_TESTS passed=154 failed=0` and 43 integration suites. All 11 projects in `examples` and the project folder saved to a new place and reopened with identical content. Not run: paid AI suites, credential isolation, Vividia link, Python environment and release media.

# GoPrevis 0.32.1 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 (0 warnings, 0 errors). Adds a native loopback-only **Streamable HTTP MCP** server (`scripts/Mcp/GoPrevisMcpHttpServer.cs`) hosted directly inside the running GoPrevis editor at `http://127.0.0.1:43900/mcp` (fallback ports `43900–43909`, aligned outside Vividia's `43700–43799` and GIS Studio's `43800–43899` blocks):
- **Zero background processes when closed:** shutting down GoPrevis or toggling **Tools → Allow local AI agents (MCP)** closes the TCP listener immediately; no helper process stays resident or locks files during updates.
- **Full MCP Streamable HTTP contract:** `GET /health`, `POST /mcp` (single and batch JSON-RPC, `Content-Length` and `Transfer-Encoding: chunked`), `OPTIONS /mcp` (`204`), `GET /mcp` (`405`), `DELETE /mcp` (`204`), `Mcp-Session-Id` mint/refresh/invalidate (`404` on unknown or stale session after editor restart), pure notifications (`202 Accepted`), DNS-rebinding & CSRF guards (`403 Forbidden` on non-loopback `Host` or `Origin`).
- **Complete 26-tool & 34-resource parity:** shared `scripts/Mcp/ProgramKnowledge.cs` serves all 22 live editor tools (serialized on the Godot main thread via `GoPrevisMcpHost.DispatchAsync`), 4 knowledge/environment tools (`get_program_guide`, `search_program_help`, `read_program_help`, `get_python_environment`) and all 34 embedded help resources directly over HTTP, while keeping passive `goprevis-mcp.exe` (`stdio`) + Named Pipe intact.
- **UI & verification:** added **Tools → Copy MCP HTTP URL**, updated **Tools → Copy MCP client configuration** to Streamable HTTP JSON, exposed `mcpUrl` in `get_scene`, added 20 automated Streamable HTTP checks to `--mcp-endpoint-test` (`28/28`) plus standalone live verifier `tools/mcp/check_http_mcp.py`.

Passed `GOPREVIS_UNIT_TESTS passed=154 failed=0`, `--mcp-endpoint-test` (`28/28`), `--anka-mcp-test` (`36/36`), `--smoke-test`, passive `check_knowledge.py` (`MCP_OFFLINE_KNOWLEDGE_OK`), and live HTTP E2E verification (`MCP_HTTP_LIVE_OK`) against the installed `0.32.1` Windows build.

# GoPrevis 0.32.0 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 (0 warnings, 0 errors). Delivers the complete Anka production MCP & rendering suite (`GP-001` through `GP-007`):
- **`GP-001` (`render_batch`, `get_render_batch_status`, `cancel_render_batch`):** shared production batch render service (`GoPrevisBatchRenderService.cs`, also invoked by `GoPrevisBatchRender.cs`), upfront revision/camera/path-collision validation (`overwrite=false` default), single-frame PNG without forced MP4, `color`/`depth`/`depth16`/`normal`/`segmentation`/`pose` passes with exact depth-to-metre formulas and `aspectFit` (`keep_width`/`keep_height`/`crop`/`letterbox`), cancellation preserving completed outputs, `skipCompleted` resume, revision-drift protection, and minimized-window pixel parity (`0` differing pixels vs shown window and vs **Export shot** dialog on `09c_Mapa_Oberonu`, tested at 1424×800 and 2816×1584).
- **`GP-002` (`sample_scene`):** exact world transform, bone, part and camera projection matrix sampling across explicit timestamps, frame indices or end-exclusive `[start, end)` intervals (528 samples for `[0, 22)` @ 24 Hz, index 300 at 12.5 s; 264 samples @ 12 Hz, index 150 at 12.5 s; JSONL file or inline JSON) with max edge reprojection error `0.31 px` against a Follow-smoothed, LookAt-targeted, lens-zooming rendered frame.
- **`GP-003` (`query_visibility`):** batch point projection, Möller–Trumbore triangle raycasting against evaluated/skinned scene geometry and alpha-cutout textures, exact `blockerObjectId`/`blockerPart`/`hitPoint`/`hitDistance`, plus optional non-MSAA quantized pixel-exact ID coverage (verified on Warehouse-18 doorway occlusion, alpha-cutout card, 12-direction 360° optical center, and `09c` Tyrnell readability).
- **`GP-004` (`export_selection_project`):** standalone portable `.goprevis` + `.assets` or `.goprevispack` subset export with transitive parent/link/camera-target dependency resolution, optional `localOrigin`/`recenterToLocalOrigin`, and `Provenance` (`sourceId` → `copyId`, `sourceRevision`) without mutating the source project.
- **`GP-005` (`create_image_plane`, `set_part_visibility`, `override_part_material`):** self-contained textured panel in metres plus per-instance part hiding and material/texture override in one Undo step, bundled portably into `.assets` and `.goprevispack` with zero temp/absolute links.
- **`GP-006`:** unified relative-path documentation (`09c_Oberon.glb` example) directly in `import_glb`, `create_image_plane`, `override_part_material` schemas and MCP docs.
- **`GP-007`:** diagnosed reload pixel differences across identical project copies in different folders (`1,743 px` color diff, `0 px` depth diff, identical matrices) to `AssetRuntimeCache` path-keyed GLB loading allocating new GPU material/mesh RIDs and flipping OpenGL draw-order ties on coplanar overlapping surfaces; added SHA-256 content-hash deduplication for self-contained `.glb` files in `AssetRuntimeCache`, reducing A/B reload differences to **`0` color pixels and `0` depth pixels across all 5 cameras** of `09c_Mapa_Oberonu`.

Passed `GOPREVIS_UNIT_TESTS passed=154 failed=0`, `--anka-mcp-test` (`42/42` including real `09c_Mapa_Oberonu` copy), `--smoke-test`, `--mcp-endpoint-test`, `--agent-inspection-test`, `--agent-construction-test`, `--shot-export-test`, `--scene-archive-test`, and `--ux-clickthrough` (`115/115`). Rebuilt the English PDF User Guide (`docs/GoPrevis-User-Guide-EN.pdf`) and verified `GoPrevis.Mcp.exe` offline knowledge (`MCP_OFFLINE_KNOWLEDGE_OK`).

# GoPrevis 0.31.7 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 on the editor started from source (0 warnings, 0 errors). This edition repairs one defect: a camera path that an external agent sends with aim points and no target object did not aim.

The MCP `camera_path` operation stored `aimPoints` but turned aiming on only when a `targetId` came with them. A camera given a path and aim points travelled the path and kept its own rotation for the whole move. The defect showed in 19 camera rides rendered from one project: every ride followed its route and looked the same way from the first frame to the last. An operation that carries `aimPoints` now turns aiming on, as the **Animated aim path** switch does in the inspector. `--scene-scale-test` has 17 checks; the new one compares the direction of the camera in the middle of its 300-point path with the direction to its aim path, and without the repair the suite stops at that check. After the repair the 19 rides were rendered again; the camera direction logged for each whole second of every ride differs from the planned direction by 1.0° at most.

The editor started from source also gains `--batch-render-test --batch-render=<plan.json>`, the run those rides were rendered with. It renders a list of shots from one project with the same export as the **Export shot** dialog and writes the camera position and direction for each whole second of every shot to its log. The Windows export does not contain it.

All 154 pure-.NET unit tests passed (`GOPREVIS_UNIT_TESTS passed=154 failed=0`), together with all 115 real-input clickthrough checks (`--ux-clickthrough`), `--smoke-test` with and without a window, `--features-test` (49 checks and 24 layout checks), `--interaction-test` (38, 15 numeric and 14 trim), `--property-animation-test` (119, also straight after `--library-browser-test`), `--timeline-workflow-test` (113), `--animal-pose-test` (88), `--library-browser-test` (20), `--scene-scale-test` (17), `--history-test` (9), `--editor-refinements-test` (40 with a window, 34 without), `--animation-editing-test` (79), `--timeline-delete-test` (42), `--mcp-endpoint-test` (16, 8 without a window), `--camera-reference-test` (30, 26 without a window), `--project-setup-test` (42, 35 without a window) and `--project-workflow-test` (184: history 9, motion 41, animals 88, setup 42, export 4). The scene archive (12), agent inspection (17), agent construction (11), AI Director (61), AI reliability (20), model picker (21), shot export (34), animated scene export (12), project file (27 and 24 layout), unsaved changes (49, with and without a window), camera tracking (32), scene settings (21, 27 appearance and 72 framing), pose (278), manual pose (71), pose correction (55 and 13 timeline), content (291), demo launch (7), car demo (22), rename (14) and editor settings (8) suites passed as well. Provider responses were simulated; no paid request was made. The live AI suites, the release media suites and `--content-expansion-test`, `--video-playback-test`, `--python-environment-test`, `--credential-isolation-test`, `--vividia-link-test` and `--large-scene-history-test` were not run.

The English user guide for this edition contains 58 pages and 28 chapters.

# GoPrevis 0.31.6 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 on the editor started from source (0 warnings, 0 errors). This edition delivers the two repairs made on `main` after the 0.31.5 installer was built: every running editor keeps a crash-recovery snapshot of its own, and the expanded Library fits into the window. The 0.31.5 notes below describe both defects and how each was reproduced. The application code of this edition is the code those notes were verified on, with the version number raised.

Each running editor writes its recovery snapshot into a folder of its own and clears only that one. A starting editor offers the snapshots of editors that are no longer running, one at a time and the newest first, also when it was started by opening a project file, and a snapshot left by 0.31.5 or older is offered as before. `--unsaved-changes-test` has 49 checks, 12 of them on recovery beside another editor, and the unit tests have 15 checks on the same behaviour. The runs with two real editors described under 0.31.5 were made on this code. An editor of 0.31.5 or older that runs beside this one still shares its snapshot with it, because that snapshot carries no lock.

The expanded Library takes the width the rest of the row can spare and keeps two or more columns of thumbnails. `--library-browser-test` has 20 checks, four of them on that fit at 1100 × 700 and 1920 × 1080 in the Layout and Camera workspaces, and `--property-animation-test` passes its 119 checks when it runs straight after `--library-browser-test`. A diagnostic run starts from the default Library and editor preferences, and `--ux-clickthrough` no longer reads or rewrites the user's own settings.

All 154 pure-.NET unit tests passed (`GOPREVIS_UNIT_TESTS passed=154 failed=0`), together with all 115 real-input clickthrough checks (`--ux-clickthrough`), `--smoke-test` with and without a window, `--features-test` (49 checks and 24 layout checks), `--interaction-test` (38, 15 numeric and 14 trim), `--property-animation-test` (119), `--timeline-workflow-test` (113), `--animal-pose-test` (88), `--library-browser-test` (20), `--scene-scale-test` (16), `--history-test` (9), `--editor-refinements-test` (40 with a window, 34 without), `--animation-editing-test` (79), `--timeline-delete-test` (42), `--mcp-endpoint-test` (16, 8 without a window), `--camera-reference-test` (30, 26 without a window), `--project-setup-test` (42, 35 without a window) and `--project-workflow-test` (184: history 9, motion 41, animals 88, setup 42, export 4). The scene archive (12), agent inspection (17), agent construction (11), AI Director (61), AI reliability (20), model picker (21), shot export (34), animated scene export (12), project file (27 and 24 layout), unsaved changes (49, with and without a window), camera tracking (32), scene settings (21, 27 appearance and 72 framing), pose (278), manual pose (71), pose correction (55 and 13 timeline), content (291), demo launch (7), car demo (22), rename (14) and editor settings (8) suites passed as well. Provider responses were simulated; no paid request was made. The live AI suites, the release media suites and `--content-expansion-test`, `--video-playback-test`, `--python-environment-test`, `--credential-isolation-test`, `--vividia-link-test` and `--large-scene-history-test` were not run.

The English user guide for this edition contains 58 pages and 28 chapters.

# GoPrevis 0.31.5 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 on the editor started from source (0 warnings, 0 errors). This edition repairs two defects: what an external agent receives while the editor window is minimized, and the camera background.

While the editor window is minimized the engine keeps stepping but draws nothing. The first `preview_frame` or `inspect_view` therefore waited for a drawn frame that never came and kept the request queue occupied; every later request, `get_scene` included, ended after 45 seconds with a closed connection and no answer, which a client reported as an unreadable stream. A capture now draws the viewports itself when the engine does not, and shot export, clean stills and the saved-pose covers use the same wait. A request the editor does not finish within 45 seconds ends with an error that names the tool and says whether the editor was still running it, was busy with another request or ran no requests at all; the editor is told to stop the overdue operation and the next request runs. The new `--mcp-endpoint-test` suite passed its 16 checks (8 without a window, where rendering is not available): results and editor errors reach the client over real named pipes, an overdue request is answered and releases the queue, a queued request is told which tool the editor was working on, a client that hangs up stops its operation, and with the window minimized `preview_frame` and `inspect_view` return the same pictures as with the window shown and a shot export writes its rendered frames, while the window stays minimized. With the earlier wait restored the suite fails. Through the published stdio helper, a minimized development editor returned a `preview_frame` PNG identical byte for byte to the one from the shown window, and an editor whose main thread was held answered `get_scene` after 45.0 seconds with the new error and served the next call.

Since 0.31.3 raised the camera reach from 500 m to 4,000 m, a camera's background image or video was not drawn. Its plane sat one metre short of the far clip, where the depth buffer no longer tells it from the far clip, so the camera preview and the piloted viewport showed only the scene background colour. The plane now lies inside the frustum and its shader writes the far depth. `--camera-reference-test` (30 checks, 26 without a window), `--project-setup-test` (42, 35 without a window) and `--project-workflow-test` (184: history 9, motion 41, animals 88, setup 42, export 4) pass; on the 0.31.4 release commit all three stop at their rendered-pixel check of the background, although the 0.31.3 and 0.31.4 notes below count project workflow among the suites that passed. A new check places an object 100 m short of the reach and requires it in front of the background; with the plane at a fixed 499 m and no depth write that check fails. Measured on the running editor, an object stays in front of the background up to 3,990 m; from 3,995 m the camera does not draw it without a background either.

All 139 pure-.NET unit tests passed (`GOPREVIS_UNIT_TESTS passed=139 failed=0`), together with all 115 real-input clickthrough checks (`--ux-clickthrough`), `--smoke-test` with and without a window, `--features-test` (49 checks and 24 layout checks), `--interaction-test` (38, 15 numeric and 14 trim), `--property-animation-test` (119), `--timeline-workflow-test` (113), `--animal-pose-test` (88), `--library-browser-test` (16), `--scene-scale-test` (16), `--history-test` (9), `--editor-refinements-test` (40 with a window, 34 without), `--animation-editing-test` (79) and `--timeline-delete-test` (42). The scene archive (12), agent inspection (17), agent construction (11), AI Director (61), AI reliability (20), model picker (21), shot export (34), animated scene export (12), project file (27 and 24 layout), unsaved changes (37), camera tracking (32), scene settings (21, 27 appearance and 72 framing), pose (278), manual pose (71), pose correction (55 and 13 timeline), content (291), demo launch (7), car demo (22), rename (14) and editor settings (8) suites passed as well. Provider responses were simulated; no paid request was made. The live AI suites, the release media suites and `--content-expansion-test`, `--video-playback-test`, `--python-environment-test`, `--credential-isolation-test`, `--vividia-link-test` and `--large-scene-history-test` were not run.

One order dependency between suites is present in this build and was repaired on `main` after it; the 0.31.5 installer does not contain the repair. `--library-browser-test` leaves the Library expanded in the settings the diagnostic runs share (`output/test-settings/library-browser.json`), and `--property-animation-test`, run after it, stopped at its 1100 × 700 layout check. The cause was a layout defect of the editor. The expanded Library took 38% of the window width and assumed that the rest of the row needed 740 px, while the inspector needs 365 to 540 px and the 3D view 340 to 620 px. At the 1,100 px minimum window width, and in the Camera workspace at every measured width up to 1,920 px, the window content was 7 to 62 px wider than the window, which cut off the right edge of the header, the inspector and the timeline. The expanded Library now takes the width the rest of the row can spare, measured from its actual minimum widths and followed when the workspace or the selection changes them, and it keeps at least two columns of thumbnails. In 96 measured combinations of workspace, window width, Library state and selection the content is no longer wider than the window. `--library-browser-test` has four new checks (20 in all) for 1100 × 700 and 1920 × 1080 windows in the Layout and Camera workspaces; with the earlier width formula it fails at the first of them. Two further changes keep the suites apart. A diagnostic run now starts from the default Library and editor preferences instead of what an earlier run saved. `--ux-clickthrough` and `--release-022-media` now count as diagnostic runs: their names do not end in `-test`, so until now they ran on the user's own settings, and `--ux-clickthrough` rewrote the user's Library and editor preferences and left the navigation preset on GoPrevis. A suite started by a switch that is not a diagnostic run now ends with `TEST_SETUP_FAILED`. After these changes `--library-browser-test` and `--property-animation-test` (119) pass in either order, with the window shown and hidden, and `--ux-clickthrough` passed its 115 checks from test settings that deliberately held an expanded Library and the Maya preset, without changing the user's settings files. The unit tests and every suite listed above were run again on the changed code and passed with the same counts.

A second defect of this build was repaired on `main` after it, and the 0.31.5 installer does not contain that repair either. Every running editor kept its crash-recovery snapshot in the same two files of one folder. This was reproduced with real editors on a private user-data folder, with edits made through the MCP helper. An editor that was closed clean deleted the snapshot of a second editor that was running with unsaved work, the second editor did not write it again in the 130 seconds that followed, and after it was killed the next start offered nothing. An editor started beside one with unsaved work offered that work for recovery, and Discard deleted the snapshot. With unsaved work in both, the snapshot held the scene of whichever editor had written last. And an editor started by opening a project file, as a double-click in Explorer starts it, deleted the snapshot a killed editor had left before it could offer it; that one was reproduced with the installed 0.31.5. Each running editor now writes into a folder of its own below the recovery folder and holds a lock file there while its snapshot exists. It clears only its own snapshot. A starting editor offers the snapshots whose editor is no longer running, one at a time and the newest first, and a snapshot that 0.31.5 or older left in the recovery folder itself is offered as before. A snapshot that was not answered, or whose recovery failed, stays for the next start; before, closing the editor deleted it. The offer shows the project name on a line of its own, where it is no longer cut off at the edge of the dialog. In the same runs on the repaired code the snapshot of the first editor survived the clean exit of the second and the kill of its own editor, and the next start offered and recovered it; an editor started beside one with unsaved work showed no offer; two editors with unsaved work kept two snapshots, and after both were killed the next start offered both, discarded one and recovered the other, which left the recovery folder empty; and an editor started with a project file offered and recovered the snapshot of a killed editor. The unit tests have 15 new checks (154 in all) and `--unsaved-changes-test` 12 new ones (49, with and without a window). Against the recovery service of 0.31.5, used the way its editor used it, two of the 15 unit checks hold and the suite stops at its first recovery check. `--project-files-test` (27 and 24 layout), `--project-workflow-test` (184), `--history-test` (9), `--project-setup-test` (42), `--scene-archive-test` (12), `--editor-settings-test` (8), `--mcp-endpoint-test` (16, 8 without a window) and `--smoke-test` with and without a window pass on the changed code; the other suites were not run again. One case is unchanged: an editor of 0.31.5 that runs beside a repaired one still shares its snapshot with it, because that snapshot carries no lock. The user guide source describes the new behaviour; the PDF was not rebuilt.

The English user guide for this edition contains 58 pages and 28 chapters.

# GoPrevis 0.31.4 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from a clean checkout (0 warnings, 0 errors; the asset import reported no errors). This edition repairs what stood behind the three suites that stopped at one check each on the 0.31.0 and 0.31.3 release commits. All three pass: `--editor-refinements-test` (34 checks without a window and 40 with one, where it also renders the control passes), `--animation-editing-test` (79 checks; it needs a window) and `--timeline-delete-test` (42 checks).

The checks had not followed the editor in three places. `--timeline-delete-test` expected the two-state key diamond; it now asserts all three documented states (keyed here, animated on another frame, unkeyed) for Position, Rotation and Scale. `--editor-refinements-test` selected keys of the Clips timeline while the Dope sheet, the default view, was shown; it now shows Clips first and restores the view afterwards. `--animation-editing-test` duplicated a group whose last key sat on the last frame of the shot, where no frame is left for a copy; it now checks that boundary and then the duplicate itself.

Two defects in the editor surfaced behind those checks and are fixed. Evaluating a time that was already shown moved the shot camera rig by a few float bits on every call, because the rotation was assigned before the scale; between two exports of one frame this changed a depth pixel by one level, which the rendered depth check of `--editor-refinements-test` caught once the suite ran that far. Scale is assigned first now, and the suite checks that six repeated evaluations leave the rig and lens transforms exactly unchanged. `Ctrl+D` in the Graph pasted the copies of keys from one curve into every displayed curve; a duplicate now stays on its own curve, one frame later, and the clipboard is untouched. When the selection already reaches the last frame of the shot, the Graph and the Dope sheet report that no frame is left for the copy, where they used to do nothing. `--animation-editing-test` covers the kept group, the shot boundary in both views, the copies on both curves and the single-curve duplicate.

All 139 pure-.NET unit tests passed (`GOPREVIS_UNIT_TESTS passed=139 failed=0`), together with all 115 real-input clickthrough checks (`--ux-clickthrough`), `--smoke-test`, `--features-test` (49 checks and 24 layout checks), `--interaction-test` (38, 15 numeric and 14 trim), `--property-animation-test` (114), `--timeline-workflow-test` (113), `--animal-pose-test` (87), `--library-browser-test` (16), `--scene-scale-test` (16) and `--history-test` (9). The scene archive (12), agent inspection (17), agent construction (11), AI Director (61), AI reliability (20), model picker (21), shot export (34) and animated scene export (12) suites passed as well, as did the project file, project workflow, unsaved changes, camera tracking, scene settings, pose, content and demo suites. Provider responses were simulated; no paid request was made.

The English user guide for this edition contains 58 pages and 28 chapters.

# GoPrevis 0.31.3 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 from a clean checkout (0 warnings, 0 errors; the asset import reported no errors). This edition removes the fixed scene-size caps. The new `--scene-scale-test` suite passed its 16 checks: a project of 1,200 objects and 130 cameras restores, saves and reopens, Undo and Redo work in it, one `apply_edits` batch of 600 operations grows it to 1,800 objects, a GLB import adds a model to a scene of 1,803 objects, an AI Director plan of 700 object changes, 110 cameras and 560 removals compiles, a camera track of 10,500 keys restores, and 300-point object, camera and aim paths, a 5,041-vertex authored mesh, a 200-point extruded outline, a 200-character object name and a 39 MiB saved animation of 4,200 channels and 105,000 keys are kept. `--large-scene-history-test` completed its open, Undo and Redo timing run and `--history-test` passed its 9 checks.

All 139 pure-.NET unit tests passed (`GOPREVIS_UNIT_TESTS passed=139 failed=0`), together with all 115 real-input clickthrough checks (`--ux-clickthrough`), `--smoke-test`, `--features-test` (49 checks and 24 layout checks), `--interaction-test` (38, 15 numeric and 14 trim), `--property-animation-test` (114), `--timeline-workflow-test` (113), `--animal-pose-test` (87) and `--library-browser-test` (16). The scene archive (12), agent inspection (17), agent construction (11), AI Director (61), AI reliability (20), model picker (21), shot export (34) and animated scene export (12) suites passed as well, as did the project file, project workflow, unsaved changes, camera tracking, scene settings, pose, content and demo suites. Provider responses were simulated; no paid request was made.

Restoring a scene (open, Undo, Redo) now releases the selected camera before its rig leaves the scene tree. The engine error this raised during development no longer appears in any suite's output.

The English user guide for this edition contains 58 pages and 28 chapters.

# GoPrevis 0.31.0 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and .NET 10 (0 warnings, 0 errors). Pro-DCC Package 2 passed all 139 pure-.NET unit tests (`GOPREVIS_UNIT_TESTS passed=139 failed=0`), all 115 real-input end-to-end UX clickthrough checks (`--ux-clickthrough`, including 40 new Package 2 assertions exercising real mouse drags, 2D planar Move handles, center Uniform Scale, `Esc`/RMB mid-drag cancel, click-to-narrow multi-selection, batch Inspector transform/display/material edits, Outliner multi-drag parenting & sibling reorder, hierarchy visibility/lock propagation, Solo/Isolate mode, exact rotated/scaled parented-child animation math, Graph `Shift+Drag` axis lock, `F9`/`Shift+F9`/`Ctrl+Shift+F9` easing, `Ctrl+X` cut, Dope Sheet `Alt+Drag` & span-handle retiming, gold diamond toggle-remove, `Shift+Scrub` keyframe snapping, Pose Copy/Paste/Reset frame & animal L↔R mirroring, `My poses` Rename/Delete, interactive 3D path waypoint editing, and Camera Pilot wheel undo coalescing), plus `--smoke-test`, `--features-test`, `--interaction-test`, `--property-animation-test`, `--timeline-workflow-test`, `--animal-pose-test` (87 checks), and `--library-browser-test` (16 checks). The English PDF User Guide (`docs/GoPrevis-User-Guide-EN.pdf`) and the published `GoPrevis.Mcp.exe` offline knowledge base were rebuilt and verified for `0.31.0`.

# GoPrevis 0.30.0 Alpha

The English user guide for this edition contains 57 pages and 28 chapters. Its clickable contents and PDF bookmarks were checked against the chapter titles and destinations. The installed-layout MCP helper serves the same 28 manual chapters from the editable XML alongside six reference topics. All workspace, Outliner, Pose, Camera and Export illustrations were captured from the modernized editor.

The Windows Python component was exercised on Windows x64 using an isolated installation directory, a PATH limited to Windows System32, conflicting Python environment variables and an unavailable package index. It created a standard venv from its own CPython 3.14.10 base, loaded NumPy 2.5.5 and Pillow 13.0.0 from that venv and passed the OpenBLAS linear algebra and PNG roundtrip checks. Native dependency inspection found the loaded libraries in Windows or in the private distribution. The existing editor smoke suite passed.

The editor's **Edit → Python environment…** dialog and the installed-layout MCP helper report the checked executable and package versions. Provider or model access is not involved. The fixed probe runs with its own closed standard input so it also completes when an MCP host waits on the server's stdio connection.

The Inno Setup lifecycle check exercised default installation, a remembered opt-out, later installation using the retained offline component, upgrade of a healthy environment, repair after removal of a compiled NumPy module and uninstall. It used a Unicode path containing spaces. The full wizard was checked for the visible component status, version line and install/skip controls.

# GoPrevis 0.27.0 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET. Via its published stdio executable, an MCP client opened a copy of the 151-object palace shot, turned its inspection camera around, rendered a floor plan clipped at 2.2 m, and selected the western marble pilaster inside the imported portal. A batch copied the pilaster, built and animated an arched door panel using the existing door's walnut finish, and built a faceted ornamental mesh from local vertices. The editor rejected a crossed outline without changing the document. The client exercised grouped Undo, removal, shot duration, FPS and resolution, saved a new archive and reopened it. The reopened project retained the working camera, materials and the panel rotation of 72 degrees at two seconds. The source archive's SHA-256 was unchanged.

Seventeen native inspection checks covered real rendered views, section height, object and material details, cancellation, pending numeric edits, selection, time and history. Eleven native construction checks exercised transforms, triangle winding, normals, texture coordinates, invalid geometry and independent archive roundtrips. The AI Director suite passed its 61 checks and 36 additional visual and tool-contract checks, including native draft inspection, copied parts, animated extrusions, new mesh construction, image delivery through all three provider protocols and checkpoint resume. Provider responses were simulated. The release build passed smoke testing with zero C# warnings and errors.

# GoPrevis 0.26.0 Alpha

On Windows x64, the public OpenRouter directory returned 218 compatible interactive models, including all seven featured and budget choices. The bundled directory supports searching before the first network response. The catalog checks cover missing or corrupt caches, an unsuccessful refresh and metadata for image input, tool use, reasoning, context, output limits and pricing.

The Godot model picker was exercised at 1100 × 700. Checks covered searching for Gemini 3.8 Flash, confirming its exact route, remembering the selection, cancelling, refreshing during a search and showing the connection for a paused request. The rendered dialog was inspected to check that the price, model identifier and action buttons fit below the list. Mock planning requests exercised each featured and budget model through the tool loop. Selection and credential tests used no paid generation requests.

All 139 unit checks, 21 model picker checks, 61 AI Director checks, 20 reliability checks, nine credential isolation checks and the Windows build smoke suite passed.

# GoPrevis 0.25.1 Alpha

Verified on Windows x64 on 2026-11-30. With the AI host's stdin pipe held open, the previous helper remained alive after editor shutdown. In the new build both pinned and automatically selected sessions ended with exit code zero and closed their response streams. Closing one of two editor processes kept the other editor's connection usable. Closing the final editor also released waiting documentation helpers. A fresh stdio connection could still read the offline guide and cold-start another editor.

Windows Setup was exercised with the two public command paths mapped by running legacy executables, with different helper versions behind those paths, and with a running replacement helper during repair. The isolated test covered rollback on a real file-sharing failure, deferred cleanup and uninstall. A real partial 0.25.0 installation with a mapped 0.24.0 alias was upgraded to 0.25.1 before retiring the obsolete processes. The installed application, runtime payload and both MCP command images were checked against the release export. Existing Codex and Claude Desktop registrations still resolve to the installed command. All 28 offline help topics passed after installation.

Use `tools/mcp/check_lifetime.py` for the editor lifetime test and `tools/installer/check_mcp_upgrade.py` for the isolated installer upgrade test. The Windows build passed its smoke suite with zero C# warnings and errors.

# GoPrevis 0.25.0 Alpha

Verified on Windows x64 with Godot 4.7.2 .NET and Blender 4.5.17 LTS. Native Blender export calls a local Blender installation. GLB and single-file JSON glTF exports are generated directly by GoPrevis.

The release editor exported the 18.5-second palace entrance shot in all three formats through its MCP tools. The actual delivered Blender project reopened with camera F active, 444 playback frames at 24 fps, 1024 × 576 resolution, six cameras, and all five imported images packed. An external Blender check matched the active camera's position, direction and field of view on every frame against the independent GoPrevis camera samples from the video render. The maximum position difference was zero, the direction-vector difference was below 0.000001, and horizontal field-of-view error was below 0.000003 degrees. The starting camera frame was rendered in Blender and inspected for the open leaves, bare marble at the entrance, runner and throne end of the hall.

Twelve native integration checks covered the file menu, embedded JSON glTF data, animated camera and object motion, playhead/document restoration, cancellation and preservation of an existing file, and export/reimport of a mocap actor and native fox. Independent Blender comparisons of deformed vertices at five sample times measured less than 0.000001 m error for each character. Additional checks covered animated lenses, material color and opacity, and an unlit textured material. The palace GLB passed the Khronos glTF Validator without errors or warnings. The humanoid/animal validation model passed with two non-root skinned-mesh advisories. The Windows build passed the smoke suite. See the [animated export guide](docs/ANIMATED-3D-EXPORT.md) and reproducible Blender checks under `tests/blender`.

# GoPrevis 0.24.0 Alpha

Verified on Windows x64 on 2026-11-30. The exported editor passed its smoke checks and compiled with zero warnings and errors. The MCP stdio executable advertises its schemas and renders the English program guide from embedded sources. Tests recovered all 22 published manual chapters and five current reference topics without launching an editor. The example edit batches match the live tool schemas.

Two separate clients making concurrent first scene requests started a single editor. A newly connected client selected the recently active editor. An existing client continued working with its original scene through focus changes. After that window closed, the client read a fresh scene revision before making edits. An explicit PID stayed bound to its requested process. A disposable editor exercised opening a project, refusing a switch with unsaved edits, saving an independent plain project, refusing an occupied Save As name, and saving and reopening a portable archive.

Windows Setup installed the stable command, updated the user PATH without introducing duplicate entries, and preserved unrelated PATH settings. Install and uninstall were exercised with isolated registration keys. A real per-user upgrade from 0.23.0 to 0.24.0 was also verified. Codex's app server discovered 14 tools and 27 resources from its registered server. Claude Desktop started the installed helper using its registered command.

The Windows setup file is unsigned. [Agent setup](docs/MCP.md) · [Agent workflows](docs/MCP-AGENT-GUIDE.md) · [Installation](docs/WINDOWS-INSTALLATION.md)

# GoPrevis 0.23.0 Alpha

Verified on Windows x64 on 2026-11-30. The release executable and application assembly report version 0.23.0. The source build completed with zero warnings and errors. The existing smoke checks, 27 project file checks, 24 layout cases and 37 unsaved-change checks passed.

**Windows installation.** The per-user setup installed the application, Start menu shortcuts, runtime, FFmpeg, MCP server and documentation in an isolated location. The installed application opened a plain project and a portable archive through the registered command forms, including paths containing spaces. An external client read each live scene using the installed MCP helper. Uninstall removed the installed program and its registrations and preserved the independent project. The setup is unsigned. Its SHA-256 is recorded beside the executable.

**Scene archives.** Twelve targeted checks exercised the editable project and standard GLB snapshot, source deduplication, external glTF textures and buffers, camera media, BVH motion and native animal actions, relocation with original sources unavailable, missing-source failure, Save and Save As. A real palace project with 151 objects and five cameras was exported and reopened. Camera A was rendered before and after reopening, including the textured floor, runner, canopy and furnishings. The native scene preserves animation. The interchange GLB samples the export time.

**Live MCP.** A separate stdio client connected to the exported Windows editor. It inspected scene and library data, imported an embedded GLB, applied a timed path and camera orbit, edited keys and received rendered PNGs. Checks covered playhead restoration, group Undo, failed batch rollback, stale revisions, explicit process selection and disconnection. Two simultaneously enabled windows required the client to select an instance. The client kept the selected instance identity until disconnection.

Installation instructions, the archive layout and client configuration are in [Windows installation](docs/WINDOWS-INSTALLATION.md), [scene archives](docs/SCENE-ARCHIVE.md) and [MCP](docs/MCP.md). Local build evidence includes the build log, archive checks, before/after palace renders, installer acceptance report and MCP camera previews under `output/`.

# GoPrevis 0.22.0 validation

Prepared: **2026-10-31**. Native Windows verification completed **2026-10-30**, before the work was paused. The resumed packaging uses that same tested executable and application assembly; no application code changed after verification. English UI, Windows x64 alpha, project schema **14** and saved-animation format **1**.

The final exported **GoPrevis.exe 0.22.0** passes **113 timeline-workflow checks** covering shared time navigation, pointer-anchored time/value zoom, Space-drag and tap-to-play, overview handles, fit and frame navigation; After Effects property shortcuts and combined reveal/hide/search behavior; real object opacity and material restoration; saved editable object, body and camera actions; update/save-as/rename/delete and library UI; independent key identities, one-step Undo, source ownership, compatible rigs, relative/absolute placement, live Follow/Look at and analytic camera movement. Moving-target camera placement, animated controller offsets, future Follow activation, legacy correction bases, corrupt entries and invalid timing are included.

The same executable also passes property animation **125**, animation editing **70**, library browser **16**, interaction **38 +15 numeric +14 trim**, timeline deletion **35**, pose corrections **55 +13 timeline**, camera tracking **32**, project workflow **181**, project files **22 +24 layout**, unsaved changes **31**, and shot export **34** checks. Export verification renders **192 frames in three synchronized color/depth/pose passes**. All **12 native suites** exit zero and their stderr logs are empty. Source compilation and the headless smoke suite pass with zero C# warnings/errors.

Actual final-build UI images were inspected, including responsive animation layouts at **1100x700**, **1280x800** and **2560x1440**. The overview reuses the transport row to preserve graph height. The graph retains a usable 100-pixel minimum plotting area in the smallest tested layout. Opacity zero hides source geometry from color/depth/pose capture; partially transparent objects retain geometric depth and pose guidance.

Evidence: `output/native-0.22.0-verified-regression-summary.json`, matching `native-0.22.0-verified-*.log` files, `output/build-goprevis-0.22.0-verified.log` and the exported build's diagnostic `output/` reports. The clean portable ZIP is created with `tools/release/package_windows.py --public`; it verifies required runtime/documentation files and archive CRC, records SHA-256 and source revision, and excludes diagnostic output, user projects and debug symbols. Packaging does not publish a release.

English usage instructions are in `docs/ANIMATION-EDITOR.md` and the portable README. The existing complete English PDF manual remains included for the broader workflow. All manual tools work without an AI key. No paid AI request or GitHub publication is part of this local build completion.

# Historical GoPrevis 0.21.1 validation

Validation date: **2026-10-28**. Windows x64 local alpha build, English UI, schema **14**. Numeric values in both animation hierarchies are editable with precise scrubbing; motion clips support Duplicate / Copy / Paste; selected keys retain their group during dragging; and the timeline distinguishes active motion from unused recorded source data. Fit source changes only the view range. Loop boundaries, actual BVH/native source lengths and held source ends remain explicit.

The final exported **GoPrevis.exe 0.21.1** passes **70 targeted animation-editing checks**, exercising real numeric controls, keyboard shortcuts, context menus and mouse drags. Coverage includes cross-object/grouped keys, partially selected summaries, common frame/boundary/collision constraints, no-op history, path relative-time validity and structural edits with Auto key; deep clip copies, compatible human/native paste, retained animated playback phase and source poses, IN limits from integrated rates, Bezier source-offset trim and body movement; actual source-duration reads, paused/disabled time curves and Fit source / Shot range. Actual final-build UI images were inspected.

The exported executable also passes property animation **122**, timeline deletion **35**, interaction **38 +15 numeric +14 trim**, pose corrections **55 +13 timeline**, camera tracking **32**, project workflow **181**, project files **22 +24 layout**, and unsaved changes **31** checks. The property suite includes real synchronized color/depth/pose frame rendering. All nine native suites exit zero and their stderr files are empty. Build and headless smoke checks pass with zero C# warnings/errors.

Evidence is in `output/native-0.21.1-regression-summary.json`, the matching native logs and final-build `output/` reports. The portable ZIP excludes diagnostic output and user projects; its CRC, required runtime files and SHA-256 are verified by `tools/release/package_windows.py`. English usage details are in `docs/ANIMATION-EDITOR.md`. This is a local build; no publication, push or paid AI request is part of this task.

# Historical GoPrevis 0.21.0 validation

Validation date: **2026-10-28**. Local Windows x64 development build, English UI, schema **14**. Adds shared scalar property channels with independent transform and joint XYZ, weighted value Bezier curves, signed velocity editing, property hierarchy and filters, key clipboard and inspector integration. Animated source rates integrate time consistently for BVH/native motion and tracking; source blending, additive pose corrections, paths and final transforms retain their order.

The new source suite passes **122 checks** including actual value/speed graph and dope-sheet events; light/Follow/scene inspector writes; IK over mocap after channel splitting; source-time pause; path progress and travel-duration changes; base-state/dirty stability; one-step Undo; empty-lens deletion without legacy reactivation; schema14 persistence and actual schema13 loading; real synchronized color/depth/pose exports; and layout/rendered UI checks at1100×700,1280×800 and2560×1440. Compilation has zero warnings/errors. The final executable also passes the122-check property suite and32 camera-tracking checks with empty stderr. Native regression coverage also passes project workflow181, pose corrections55 +13 timeline, timeline deletion35, interaction38 +15 numeric +14 trim, project files22 +24 layout, unsaved changes31, and shot export34 with192 frames /3 passes. Final reports accompany the local build.

The English animation-editor guide is docs/ANIMATION-EDITOR.md. This version does not claim complete Blender/Maya DCC equivalence: modeling, arbitrary rig construction, shape keys, expressions/drivers, simulation baking and a general NLA/constraint editor remain outside this change. No release or paid AI calls are part of this implementation task. Deferred3DGS research remains separate.

# Historical GoPrevis 0.20.0 validation


Validation date: **2026-10-27**. Windows x64, schema **13**, English UI. Restores reading Vividia's existing OpenRouter / Gemini key on the same computer (**Use existing Vividia key** / **Stop using the Vividia key**, offered only when Vividia keeps a key for the provider; nothing is copied), adds the shot's content to the export manifest (`shot`, schema 1: objects with colours, motions, paths and in-frame spans, cameras with their movement) and **→ Vividia** / **→ Vividia Pro** in the *Shot exported* window.

The exported **GoPrevis.exe 0.20.0** passes **9 credential** checks (Vividia's entry names only for OpenRouter and Gemini, the choice survives save and load, Vividia's key is read only when chosen, the button is offered exactly when Vividia keeps a key, no key reaches the UI, the status names Vividia's key), **34 shot-export** checks (the earlier 31 plus the manifest's shot content, the walking figure's motion and path times, and its in-frame spans) and **4 Vividia-link** checks against Vividia and Vividia Pro 0.15.37 (a Vividia found by its `vividia-app.json`, a short shot exported with its content, the export window offering the Vividia, the hand-over). Vividia's own check confirmed each import: three clips of the shot with its content (14/14 in Vividia and in Vividia Pro). All native stderr logs are empty; the C# build has zero warnings and errors. No paid AI calls.

# Historical GoPrevis 0.19.1 validation

Validation date: **2026-10-26**. Windows x64, schema **13**, English UI. Removes the external VIVIDIA credential bridge from production code, UI, startup flags and live-test configuration. AI uses only provider environment variables, this product's own OS credential names or session keys. Existing external-source flags are ignored and are omitted when preferences are saved; no secret was copied or modified in another application.

Seven deterministic isolation checks cover all three provider credential target lists, retired-settings migration, the actual connection dialog, a blank secret input and independent connection status. The real provider-format and planner tests run with fixtures and make no paid API request. A real saved 103-object street scene provides current 1280×800 UI images and a complete 360-frame 1280×720 / 24fps color/depth/pose export for draft release material. The AI UI image shows an unsubmitted example prompt and explicitly requires the user's own key; it does not portray a new live generation.

The release copy and media are drafts for Petr's review. No GitHub Release, public upload, source-visibility change, email or social publication was made. Current reports and exact binary identity accompany the local build. Historical development evidence below records earlier internal credential testing and is not a current connection capability.

The English beginner manual is a **41-page PDF with 22 chapters**, clickable contents and bookmarks, actual application images, a full keyboard/mouse reference, step-by-step scene/pose/motion/path/camera/export workflows, troubleshooting and the saved street example. The optional AI chapter preserves the complete no-key manual workflow. Every page was rendered with Poppler and visually inspected. PDF extraction checks found no text outside the safe page bounds; all 22 bookmarks and 44 chapter links are present. Editable XML, original captures and the ReportLab builder are in docs/manual; the same PDF is bundled beside the executable and under docs/.

Nine native regression suites pass: credential isolation (7), AI integration (55), resumable reliability (20), semantics (22), library browser (16), project files (22 plus 24 layout cases), unsaved changes (31), project workflow (181) and branding (14). Compilation has zero warnings/errors and the source smoke suite passes. The 360-frame street export completed all three MP4/PNG passes. Its stderr contains one Godot C# wrapper/GC-handle diagnostic during a depth-material swap; this did not abort export. Selected actual color/depth/pose frames, frame counts and encoded video timing were checked. The remaining nine native suite stderr logs are empty. No paid AI calls were made.

# Historical GoPrevis 0.19.0 validation

Validation date: **2026-10-26**. Windows x64, English UI, schema **13**. Adds six ordinary-proportion rigged animals (Cat, Dog, Pig, Sheep, Rabbit, Eagle), 17 compatible native actions and all **84 usable actions** from the publisher's free Standard Universal Animation Libraries 1 and 2. No GobKit content or paid archive is included. Catalog totals: **290 models, 19 animals, 558 motion cards**. Original licenses and content/source hashes are retained.

The 84 source humanoid actions are calibrated against the original A_TPose and exported as 30fps BVH for the existing prepared human rig. The source calibration action is excluded. Global rotation deltas, recognizable joints and correctly oriented leaf offsets preserve the retargeting convention. The actual forward-walk gait check measures face/travel approximately **0.99998**, toe/travel **0.99553** and stance opposition **0.98173**. These demonstrate direction and stepping; path speed still needs to match the chosen motion and there is no automatic foot locking.

The new animals retain their actual multi-joint source skeletons and weighted feet. Unweighted control helpers are hidden from posing; friendly bone names and source-axis normalization are provided. Detached deforming pig/sheep feet are linked to their lower legs while source global animation is preserved. Skinned bounds support normalized dimensions, grounding, selection and framing for the new rigs. **133 content expansion checks** pass all humanoid retargets, gait, six model scales, weighted-paw IK movement, helper filtering and all native clips. **358 animal repair checks** verify source pose geometry and existing/new foot editing. The earlier content workflow now exercises **290 models / 558 motions / 18 prepared content animals**, with 291 checks including actual drops, compatible animation and portable save/reopen.

The library is a continuous thumbnail grid with a widened dock, category/actor/source facets, multiword search, favorites, recent use and named collections. Settings restore queries, filters, selection and scroll state across sections/reloads. The scene remains visible for dragging; source animation loads only for the selected preview. **Collapse keeps two columns** after accounting for style margins, spacing and scrollbar; Expand increases the column count. **16 browser checks** verify these behaviors and real source application, with actual application screenshots. Library Delete is consumed without removing scene objects or bundled catalog data.

Final native checks pass **133 content expansion**, **16 browser**, **291 complete content workflow**, **358 animal repair**, **38 interaction + 15 numeric + 14 trim**, **55 AI integration** (12 visual contracts), **22 semantic**, **35 timeline deletion**, **39 editor**, **55 pose + 13 pose timeline**, **181 project workflow**, **32 tracking**, **31 unsaved change**, **22 project files + 24 layout**, **14 rename** and **7 demo launch** checks. All native stderr logs are empty, the compiler has zero warnings/errors and the source smoke suite passes. No provider API calls were made for this release.

Current build/test reports and runtime hashes are recorded in the portable validation folder and BUILD-INFO.json. Historical evidence follows.

# Historical GoPrevis 0.18.3 validation

Validation date: **2026-10-26**. Windows x64; project schema remains **13**. Fixes Delete and context deletion for selected human/animal motion clips, adds selectable camera movement spans and whole-track deletion, and fixes right-click removal of path points. Selection highlights identify the deletion target; clearing selection after deletion prevents a later Delete from removing another element or the model/camera. The existing inspector Remove clip shares the same operation.

The timeline deletion suite passes **35 checks** through actual timeline mouse/keyboard/context-menu events and real animation data. Coverage includes one of two overlapping library motions; preservation of actors/cameras, paths and pose layers; corrected remaining blend overlap; one-step Undo/Redo and dirty state; targeting the right-clicked clip; stopping actual leg animation after final-clip removal; portable save/reopen without restoring deleted motion; native animal removal/restoration; imported-animation fallback removal/reopen; whole motion, transform, lens, joint, pose and path tracks; individual XYZ/lens/path/pose keys; camera movement deletion while retaining underlying keys; whole camera animation removal; out-of-range track keys; text-entry protection; empty-selection safety and selection replacement.

Final native checks pass **35 timeline deletion**, **39 editor**, **55 pose + 13 pose timeline**, **38 interaction + 15 numeric + 14 trim**, **163 project workflow**, **22 camera/locomotion semantic**, **32 camera tracking**, **31 unsaved-change**, **22 project-file + 24 layout**, **315 animal repair**, **14 rename** and **7 demo-launch** checks. All native stderr logs are empty; the compiler has zero warnings/errors and the source smoke suite passes.

Actual application screenshots show the selected clip and its English context menu. Source builds report zero warnings/errors. Final executable regression results and build identity are recorded in validation/ and BUILD-INFO.json. User-saved workspace projects remain untouched and excluded from the package. Historical validation follows.

# Historical GoPrevis 0.18.2 validation

Validation date: **2026-10-26**. Windows x64, schema **13**, English UI. Adds content-based dirty tracking, a header/native-title asterisk and Save / Discard / Cancel protection for native close, Open, New scene and opening the demo. Save/Save As and Undo/Redo update the dirty state; cancelling the save picker or a failed save blocks the pending action. Playback/scrubbing and working-view navigation are excluded. AI rehearsals suspend dirty polling; an in-progress AI/export operation restores its scene before a transition proceeds.

The unsaved-changes suite exercises actual controls and the native close signal: clean playback, object/camera/pose/duration edits, exact Undo/Redo restoration, manual value restoration, Save/Discard/Cancel, preservation after cancellation or failed save, guarded Open/New, untitled Save As, cancellation of a pending action and duplicate request suppression. The exported package also verifies user-saved projects and adjacent .assets folders are excluded from resources. Existing user project files in the workspace are preserved and excluded from the change commit and package.

Final Windows checks pass **31 unsaved-change**, **22 project-file + 24 layout**, **39 editor**, **9 history**, **7 demo launch**, **14 rename**, **55 AI integration** (12 visual contracts), **22 semantic**, **163 project workflow** and **29 camera reference** checks. The compiler reports zero warnings/errors; source smoke checks pass and all native stderr logs are empty. Temporary AI rendering preserves the clean document; an exclusive AI window releases correctly before the save prompt; pending inspector text is committed before the check. No provider API calls were made for this patch.

Final Windows logs, reports and actual rendered screenshots are in validation/. BUILD-INFO.json records the exact source commit and runtime hashes. Prior release validation follows as historical evidence.

# Historical GoPrevis 0.18.1 validation

Validation date: **2026-10-26**. Windows x64; schema remains **13**. Adds **File → Save project as… / Ctrl+Shift+S**, current project name in the application header and native title, Untitled for new scenes, full-path tooltip and ellipsis for long names.

The project-file suite passes **22 checks plus 24 responsive-layout checks**: real Save As menu/picker, current folder/name, cancellation, shortcut routing, automatic extension, unchanged original file bytes, copied model/motion assets, reopening the portable copy, subsequent Ctrl+S writing only the active copy, retention of the copy after Undo/Redo of older edits, failed-save identity preservation, Open/New/Undo/Redo identity updates and layout at 1280×800, 1920×1080 and 2560×1440. Actual application screenshots verify the saved filename and Save As dialog. The Windows executable, smoke checks and relevant editor/history/demo/rename regressions are verified; exact logs accompany the delivery.

Final native regressions pass **39 editor refinements, 9 history, 7 demo launch, 14 rename, 55 AI integration** (12 visual provider contracts), and **163 project workflow** checks. All native stderr logs are empty; the compiler reports zero warnings/errors and source smoke checks pass.

The previous 0.18.0 AI/animation evidence below remains historical; this patch makes no provider calls to validate project saving. BUILD-INFO.json identifies the current source commit and runtime hashes.

# Historical GoPrevis 0.18.0 validation

Validation date: **2026-10-26**. Windows x64, Godot 4.7.2 .NET, bundled .NET 10.0.13. English UI. Format **13** adds independent camera aim paths and linked lines; formats 1–12 and legacy extensions remain readable. The private GitHub repository remains https://github.com/petrsajner/GoPrevis.

## Resumable director and reference sketches

**GPT-6.1 Sol / High through OpenRouter is the default**, explicitly requested by Petr. Former application-wide step, output-token and scene-context character limits are removed. Known model native completion capacity is requested; intrinsic provider context/output limits still apply. Every successful paid response and completed tool is checkpointed before continuing. Staged scene sections, original scene, input images, preview decisions and usage survive a pause/restart. Resume reuses received work and restores the original starting scene when needed, retaining the current scene in Undo. No key is serialized or bundled. Additional provider calls on resume are still billable.

Deterministic reliability checks exercise 90000 aggregate output tokens, saved paid-response replay without another charge, provider-truncated JSON retention/continuation, 150-object staging and compilation, independent held-camera pan and flight, continuous velocity after a hold, retiming both camera curves through the real inspector, a leash following an actual animated hand, schema-13 save/reopen, the real compact sketch UI and initial image payloads for all three providers. Source builds pass with zero warnings/errors. Final executable results are recorded in the portable validation logs and BUILD-INFO.json.

**Live sketch interpretation:** Sol / High receives an actual hand-drawn top view made through the application, with a rectangle and circle and a symbol legend. The textual prompt gives no left/right or depth positions. The resulting car is correctly left/front of the tree, using X/Z ground coordinates; the agent receives and assesses real rendered composition before committing. Five live checks cover spatial interpretation, visual assessment, retained attachment and 48-frame export. This demonstrates this input case, not universal understanding of any ambiguous sketch. Input PNG, drawing UI, generated scene, plan, usage and rendered video accompany the delivery.

**Live curved walk and orbit:** Sol / High builds a mocap walk on an oriented curved route and a continuous analytic 360-degree camera orbit. Eight checks verify no baked route/orbit approximations, explicit preview assessment, visible face/velocity agreement, uniform orbit speed and full 192-frame RGB/depth/pose export. The 22 deterministic semantic checks also retain the independent actual-foot diagnostic and deliberately reversed-character counterexample.

The final Windows executable passes **20 reliability**, **14 rename**, **55 AI integration** (including the 12 visual transport contracts), **22 semantic**, **39 editor**, **32 tracking**, **163 project workflow**, **55 additive pose + 13 timeline**, **21 scene settings + 27 appearance + 72 framing**, and **13 GPU scene-display** checks. Live native Sol / High tests pass **8 walk/orbit** and **5 sketch-reference** checks. All these native stderr logs are empty; the compiler reports zero warnings/errors and the source smoke suite passes. Normal user preferences are verified as OpenRouter / openai/gpt-6.1-sol with the existing authorized VIVIDIA connection source.

## Supplied 15-second city shot

The complete Czech brief is exercised verbatim through the actual director. Sol / High stages the scene, renders several proposals, then revises tree occlusion, building/shop-front visibility and final two-person framing before accepting and applying it. Result: **103 objects**, four road lanes, opposing moving traffic, parked cars, walking pedestrians/dogs with live attached leashes, trees, buildings and shop fronts. Its camera has **separate position and aim paths**, rising over the road, descending beside the shop wall and ending in a frontal upper-body two-shot.

**13 live checks pass**, including traffic in both directions, animated dogs/leashes, storefronts, independent camera paths, the rise, both faces visible and facing the final camera, useful final framing, and a **360-frame 1280×720 / 24fps export** with RGB/depth/pose PNG sequences and three MP4 videos. The director used **28 provider requests**, **1488709 cumulative input tokens**, **47526 output tokens**, provider-reported usage **$0.9051937**. It continued successfully beyond both former step/output limits. These figures describe this run, not a fixed scene price. The camera/mannequin/streetscape images are actual application renders.

The portable city example has its own source-asset folder and requires no API request to open, edit or play. BUILD-INFO.json ties runtime hashes, test results and live records to the source commit. ZIP entries are read back for CRC verification. Historical evidence follows.

# Historical GoPrevis 0.17.0 validation

Validation date: **2026-10-26**. Windows x64; Godot 4.7.2 .NET / .NET 10.0.13. Product, assembly, executable, source namespace and private GitHub repository are renamed **GoPrevis**. UI remains English. Project format **12** adds native camera Orbit/Path data. `.goprevis` is the default extension; `.genprevis`/`.previs` and formats 1–11 remain readable. GenPrevis user settings/poses migrate once; existing OS credentials are referenced without copying them into projects or builds.

## Program-aware director and native camera motion

The director now uses High reasoning and six concrete tools: program guide, scene inspection, library search, measured asset details, proposal inspection and commit by reviewed planId. It can no longer commit an unreviewed plan. Semantic review catches character/car travel approximated by position keys, missing path orientation, forward-facing mismatches from base/manual yaw, double root/path translation, sparse keyframed camera curves, conflicting camera controllers and an orbit intersecting its subject's measured bounds. Constant-speed path timing uses arc-length waypoint fractions. Explicit artistic facing/manual exceptions remain available.

**22 source semantic checks** cover valid native operations; rejection of keyframe walking, disabled orientation, backward-facing forward walking, double translation, a four-key polygonal orbit and an orbit inside the subject; actual asset geometry; one-step commit; zero baked orbit keys; **801 actual time samples** with constant radius/aim and speed ratio approximately **1.000064**; internal performer forward/tangent agreement; exact 360° closure; reverse/fractional seeking; viewport correction without destroying the move; save/reopen and a real **192-frame RGB/depth/pose MP4+PNG** export. Four additional checks independently measure the **actual retargeted feet/hips/toes/front**, supply real camera/gait filmstrips, preserve the original document/history after rehearsal, and reject deliberately reversed whole-character orientation. The internal heading-vector check alone was insufficient and is no longer treated as proof of correct visible facing.

Human BVH sources authored with +Z forward are converted consistently to the prepared rig's -Z convention before retargeting/blending: joint rotations, reference aims and root curves use the same coordinate transform. Frame order and playback speed are not reversed. This corrects the relationship between character front, the source step and route alignment while retaining original source file bytes. A recorded CMU walk measured over 106 contact intervals gives stance-opposition approximately **+0.63**, toe/travel agreement **0.99** and visible face/travel agreement **0.96**. A whole-character 180° reversal is rejected by this independent actual-foot test.

The base AI integration suite passes **55** checks plus **12 visual transport/gate contracts**. All three providers receive image parts in their actual request format; a commit attempted before preview assessment is refused. The live model must explicitly assess the rendered frames via `assess_preview` before applying the accepted plan. The rehearsal uses the same application evaluation/rendering functions as final playback, then restores the original project, selection, time and history. Previews exclude editor chrome and API-key UI. Source and native screenshots verify compact dialogs.

A live OpenRouter Luna / High test from a Czech shot description searches assets, reads the guide/real geometry, inspects/corrects its proposal, receives actual camera and side-view gait filmstrips, assesses them, then creates forward walking on an oriented path and a full analytic orbit with zero transform-key approximation. Eight live checks verify those choices, explicit rendered-preview assessment, independent visible-face/travel agreement, continuous orbit speed, and a complete 192-frame exported shot. In the source live rehearsal the agent rejected an initial camera for foot occlusion, raised it, rendered again and accepted the revised result. Actual proposals, filmstrips, observations, token usage and rendered videos accompany the delivery. These are tested cases rather than a guarantee of ideal staging/composition for every prompt. Optional GPT-6.1 Sol is exposed as a quality preset; it was not billed or selected automatically.

The same runtime renders working, camera-preview and exported frames. Native camera movement persists across save/reopen/Undo/Redo and uses an explicit labeled timeline span plus a viewport trajectory. Position/aim keys retained beneath an active movement resume when it is disabled. UI parameters and Shift gizmos edit the move, preserving its procedural representation.

The repository is **https://github.com/petrsajner/GoPrevis**, with private visibility and history retained. Older named builds and tests below are historical evidence under the previous product identity. `BUILD-INFO.json` identifies the current source commit, runtime hashes, checks and live usage. ZIP entries are read back for CRC verification.

## Historical GenPrevis 0.16.0 validation

Validation date: **2026-10-26**. Tested delivery: **Windows x64**, Godot 4.7.2 .NET / self-contained .NET 10.0.13. Project format remains **11**. All authored UI is English.

## 0.16.0 AI Director

The first AI implementation performs real provider calls and creates ordinary editable project data. The default is `openai/gpt-6-luna` through OpenRouter. Direct OpenAI Responses `gpt-6-luna`, native Google `gemini-3.8-flash`, and a custom OpenRouter model are selectable. OpenRouter and Google were exercised live using the user's authorized existing VIVIDIA Windows credential entries. The direct OpenAI transport is covered by a deterministic HTTP contract test; no live direct OpenAI key was used. VIVIDIA's source/settings/credentials were not modified, no key was copied into the workspace, and only nonsecret connection-source preferences are retained by GenPrevis.

**48 deterministic integration checks** exercise staged validation, finite spatial values, path order, rig compatibility, tracking references, real chair-seat placement, car start/turn/stop, actual skeletal motion plus travel, additive head keys, live Follow/Look at after path edits, one-step Undo/Redo, rollback after runtime native-rig validation, cancellation, native animal playback, portable save/reopen, human-friendly dog/breed search, clean new-scene context, preservation/clearing of selected animation layers, all three HTTP tool-loop formats and token accounting, the real nested connection UI, secret-input clearing and responsive desktop layout. The UI size checks assert a compact AI window with Build/View controls inside its bounds and a compact nested connection window. Corrected screenshot evidence verifies the first-open auto-wrap minimum-size issue is resolved.

Live Luna creates a shot from a Czech description: a blue car accelerates, turns and stops, a person follows a separate path with real mocap and additive head-turn keys, two trees provide context, and the active camera uses live Follow/Look at. A subsequent live prompt increases the camera's distance/height while retaining all object IDs, source clips, paths and correction keys. Live Gemini creates a rigged Husky running along a curve toward a person, sequences compatible Gallop/Idle sources, and binds its active camera to the dog. Each generated shot is saved as a portable `.genprevis` document and rendered to **96 frames at 960×540/12 fps**, including RGB/depth/pose PNGs and three MP4s. Model plans, token/cost metadata, reports, screenshots, representative frames and videos accompany the portable package. These are functional test shots with different prompts, not a controlled comparative quality benchmark.

Costs shown in `usage.json` use OpenRouter-reported usage cost where supplied, otherwise documented Standard estimates. Reasoning tokens are included. Custom-model cost is left unavailable if the router supplies no cost, rather than using Luna prices for a different model. Official list rates are [OpenAI Luna](https://developers.openai.com/api/docs/models/gpt-6-luna) $0.10/$0.50 input/output per million tokens and [Gemini 3.8 Flash](https://ai.google.dev/gemini-api/docs/pricing#gemini-3.8-flash) $0.75/$3.75 through December 31, 2026; Gemini rates double from January 1, 2027. Task costs depend on context, caching and correction rounds.

The same Windows delivery runs the existing **39 editor refinements**, **163 project workflow** (9 history, 41 object motion, 70 animal posing, 39 setup, 4 export), **55 additive-pose + 13 correction-timeline**, and **21 scene + 27 appearance + 72 framing + 13 GPU scene/depth** checks. All versioned native stderr logs must be empty. Build/source smoke and compiler diagnostics are recorded separately. `BUILD-INFO.json` identifies the exact source commit, model routes, test counts, live usage metadata and binary hashes. Final ZIP contents are read back for CRC verification.

Limits: the first AI planner uses structured geometry/library information, without rendered-image feedback. It does not guarantee collision-free staging or ideal camera composition. Plans are limited to eight API requests, 45000 output tokens, 100 changed objects and 180000 characters of existing-scene context. Existing project source-file paths and provider keys are excluded from model context. AI cannot execute code, read arbitrary files, save/export on its own or change connections. Review the shot and refine it with another prompt or manual tools. macOS/Linux packaging and native credential integration are not claimed as tested.

## Historical GenPrevis 0.15.0 validation

Validation date: **2026-10-25**. Tested platform: **Windows x64**. UI remains English. Project format **11** adds independently editable point/directional light objects; formats **1–10** are accepted.

## 0.15.0 editor and lighting checks

The editor refinement suite exercises actual Save dialog confirmation, actual timeline widget input, the scene transform gizmo, visible light inspector controls, portable file roundtrips and GPU rendering. **39 checks** cover:

- Automatic `.genprevis` extension for bare and dotted names, no double extension, retained legacy filenames, and confirming the real Save dialog with only a typed name.
- Nine unique selected keys across camera position/lens, path waypoints, object XYZ transform channels and additive pose/root corrections. Summary/expanded rows deduplicate. Delete preserves scene objects, unrelated times and coincident unselected channels. One Undo/Redo reverses/repeats the whole batch. Text input is protected; Ctrl rectangle-add and Ctrl-click toggling work.
- Actual Ctrl scale-cube dragging preserves a nonuniform XYZ ratio and one history step. Cubes turn yellow before dragging and return to axis colors on Ctrl release. Shared minimum/maximum factors preserve proportions at scale limits.
- Point/directional light creation through discoverable Objects scene controls, real property changes, range only for point lights, editor-only nonshadowing handles, neutral startup, independent save/reopen and Undo of Cast shadows.
- Geometric shadows verified by changed camera pixels for both light types. Each light also passes a paired **actual shot export** with/without shadows, including first-frame shadow rendering. Geometric depth PNGs are byte-identical across the shadow toggle. GPU proof images accompany the report. Compatibility rendering uses cubemap point shadows, 2048-pixel positional atlases, and separate point/directional bias settings to avoid floor self-shadow artifacts.

Source regressions also pass **38 interaction + 15 precision-number + 14 trim checks**, and **55 additive-pose + 13 correction-timeline checks**. Original animal source/rig assets remain unchanged. AI scene control remains a documented proposal; the model-selection and command-interface design is in section 12 of `NAVRH-GENPREVIS.md`. No AI API integration or paid evaluation is claimed by this release.

Evidence uses `output/{editor-refinements,interaction,correction}-source-0.15.0.log` and the corresponding reports; the portable validation folder records the exported executable's independent checks. `BUILD-INFO.json` identifies the exact commit and runtime hashes. Final portable ZIP entries are read back for CRC verification.

The exported **GenPrevis.exe 0.15.0.0** independently passes **39 editor refinements**, **38 interaction + 15 numeric + 14 trim**, **55 pose corrections + 13 pose-key timeline**, **163 project workflow** (history 9, object motion 41, animal posing 70, setup 39, export 4), **21 scene + 27 appearance + 72 framing + 13 GPU scene/depth**, and **31 complete-shot export checks** (192 Full-HD frames, RGB/depth/pose MP4 and PNG). All six versioned native stderr logs are empty. The two paired lighting exports are additional first-frame shadow/depth checks inside the 39-check suite. The Windows build completes with zero compiler warnings/errors and the source smoke suite passes. The portable example `examples/lights.genprevis` contains a point light and a separately editable disabled directional light.

## Historical GenPrevis 0.14.0 validation

Validation date: **2026-10-25**. Development/verified platform: **Windows x64**.

This release renames the product, C# solution/assembly, Windows executable and private GitHub repository to **GenPrevis**. UI remains English. It also repairs the complete deforming foot chains of the twelve Quaternius animals and fixes first-motion placement and looping. Project format **10** preserves repaired native pose snapshots; formats **1–9** and legacy `.previs` filenames remain supported.

## Independent 0.14.0 Windows delivery

The renamed source builds with zero warnings/errors. The exported executable reports **GenPrevis / 0.14.0.0** in native file metadata. Its embedded 256-pixel PNG icon was extracted from the PE resource tree and compared byte-for-byte as RGBA pixels with the approved ICO image (`WINDOWS_ICON_OK resources=6 approved256px=true`). The source PNG is the user-approved opaque blue 3D mannequin on a light perspective-grid floor; ICO source includes 16/24/32/48/64/128/256 sizes. Generation and final prompt are documented in `assets/genprevis-icon-notes.md`.

- **Rename checks: 13** — identity/assembly/header/native window title, `.genprevis` default saves, new and legacy filename loading, non-destructive one-time user-profile migration, opaque icon and new exported application metadata.
- **Animal repair checks: 315** — all 48 Quaternius feet lift with complete ancestor chains and move actual skin-weighted mesh vertices; all **155 native clips** (152 Quaternius + three classic Fox clips) preserve authored relative joint transforms above root-locomotion alignment at five sampled times each. The donkey gallop replaces automatic idle immediately, loops throughout the shot and remains animated after four seconds. Lifted-foot corrections survive a real save/reopen.
- **Existing animal posing: 70** — IK lengths, manual head/limb changes, viewport gestures, motion layering, Undo/Redo, saved native poses and project roundtrip.

Evidence: `output/packaged-genprevis-0.14.0-{rename,animal-repair,animal-pose}.log` and the corresponding report files. Original vendor GLB bytes are unchanged. Deforming foot/toe bones retain their stable names for project compatibility; the inspector displays friendly Front/Back foot and toes labels. Nondeforming pole helpers remain hidden. Native animation TRS tracks are sampled directly before hierarchy conversion and final source blending, so editor rest-pose changes cannot alter animation sampling.

Automatic initial native clips carry a placeholder flag. A first library drop replaces that placeholder; editing its timing or animation promotes it to an authored clip. The first looping native motion spans the remaining shot (minimum three seconds), repeating the original short source cycle. Subsequent authored clips retain append/crossfade semantics, and one-shot actions retain their source duration. Older full-shot automatic idle clips are recognized conservatively on load.

The same package runs the content/library, project workflow, camera tracking, scene/display and rendered smoke regressions; the complete-shot exporter additionally verifies a real eight-second 192-frame Full-HD Color/Depth/Pose MP4+PNG export. PCK inventory retains 567 source assets, 859 covers and 118 bundled poses without missing files. Versioned logs and reports are supplied in the portable validation folder.

The GitHub repository is **https://github.com/petrsajner/GenPrevis**, with private visibility preserved. Old build names and dated test paths in the sections below remain historical evidence under the previous product name. `BUILD-INFO.json` records the exact renamed source commit, current schema, icon/runtime hashes and test counts. The final ZIP is read back completely for CRC verification and has a SHA-256 sidecar.

## Historical Previs 0.13.0 evidence

This revision adds live camera Follow / Look at constraints, persistent background-picker folders, continuous raw-video decoding, and visible version/copyright branding. The app UI remains English. Project format **9** stores live camera bindings; formats **1–8** remain migration inputs.

## Independent 0.13.0 Windows delivery

The integrated source and exported Windows executable build with **zero warnings/errors**. Native executable checks pass:

| Suite | Checks | Scope |
| --- | ---: | --- |
| Camera Follow / Look at | 32 | Independent targets, distance/height/side offsets, changed target paths, exact/smoothed reverse seeking, frame-rate-independent evaluation, manual XYZ/gizmo correction routing, retained source keys, Undo/Redo, duplication, missing targets, save/reopen, presets and pure human/native history sampling |
| Video playback | 29 | Real 1080p25/30 playback, decoder reuse, bounded buffers, independent exact source-frame hashes, fractional 29.97 fps, rotated phone video, EOF, terminal errors, per-camera cache reuse and export pause/resume |
| Editor settings and branding | 8 | Actual background pickers across cameras, cancellation, persisted directory reload, removed-folder fallback, damaged preferences, visible version and copyright |
| Live car example | 22 | 301 exact car/camera samples, path-edit response without rebaking, zero camera TRS keys, reverse seek, portable roundtrip, stop at 10.012 seconds and a complete 300-frame rendered MP4 |

Logs: `output/packaged-0.13.0-{camera-tracking,video-playback,editor-settings,car-demo}.log`. All stderr logs are empty. The example’s active camera uses Follow + Look at bindings to `demo-car`; both camera position/rotation key arrays are empty.

### Real-time video measurements

The exported executable plays real **1920×1080 H.264** sources into its actual camera-reference texture using a **960×540 editor preview**. The backend is **CPU FFmpeg**, with a persistent raw-RGB pipe and no GPU decoder dependency.

| Source | Distinct displayed frames | Real elapsed time | Maximum sampled lag | Decoder launches | Initial probe/decode/display |
| --- | ---: | ---: | ---: | ---: | ---: |
| 25 fps | 63 | 2.516 s | 0 ms | 1 | 313 ms |
| 30 fps | 76 | 2.518 s | 0 ms | 1 | 130 ms |

These are machine-specific measured results, not a guarantee for every source codec/resolution or computer. Buffers measured **49,766,400 bytes per source**, within the 48 MiB budget; at most two sources are retained. Normal playback does not launch a decoder or encode/decode PNGs for each frame. Cached requests upload synchronously to a reused texture; uncached jumps seek asynchronously. Exact frame 5 is compared against independent FFmpeg `select(n=5)` output, including reverse/fractional-rate cases. Source files remain unchanged. Performance evidence is `build/Previs-0.13.0-Windows/output/video-playback-checks/report.json`; the portable validation folder contains a copy.

The exported executable also passes **29 per-camera-background checks**, the existing **163-check project workflow**, **7 demo-opening checks**, **21 scene/placement + 27 appearance + 72 framing + 13 GPU scene/depth checks**, **38 interaction + 15 numeric + 14 trim checks**, and rendered full-HD smoke. Their logs are `output/packaged-0.13.0-{camera-reference,project-workflow,demo-launch,scene-settings,interaction,smoke}.log`, all with empty stderr. Source layout checks pass **24 assertions** at logical 1280×800, 1920×1080 and 2560×1440. PCK inventory confirms 567 source resources, 859 covers and 118 bundled poses, with no missing files.

Actual source UI interaction verifies selecting a car, selecting a camera, enabling Follow and Look at, choosing targets and showing live status (`output/CameraTrackingUiProbe-0.13.0.log`). Its target lists are cached during playback so open dropdowns are not rebuilt every frame. The application header reads **PREVIS 0.13.0**, the footer displays **© Petr Sajner 2026**, and the exported executable’s native file metadata reports version **0.13.0.0** and the same copyright.

The portable package includes the updated live-follow example, one-click launcher, MP4 preview and validation evidence. `BUILD-INFO.json` records exact source commit, live bindings, test counts, measured video performance and binary hashes. All ZIP entries are read back for CRC validation and a SHA-256 sidecar is written. Windows x64 is the tested platform.

## Historical 0.12.0 evidence

This revision supplies a ready-to-play car shot and moves image/video backgrounds from global project setup to independent camera properties. UI remains English. Project format **8** stores per-camera references; formats **1–7** remain migration inputs.

## Independent 0.12.0 Windows delivery

The final integrated build has **zero warnings/errors**. The exported Windows executable passes:

| Suite | Checks | Evidence |
| --- | ---: | --- |
| Per-camera backgrounds | 29 | Distinct images and rendered pixels, source-time offsets and opacity for a shared video, cancellation on camera switch, Undo/Redo, duplication/deletion, portable assets, content-addressed reuse safety, v7 migration without mutating inputs, unchanged clean exports |
| Ready-made car shot | 17 | 12 seconds / 25 fps, opening and final stationary beats, continuous acceleration/deceleration, near-constant cruise through the turn, correct heading and safe camera composition at all 301 sampled times, reverse seeking, portable roundtrip and a real 300-frame MP4 |
| Demo opening | 7 | Actual File menu action, automatic following-camera view, frame zero, untitled Save As behavior, visible background shortcut and Space playback after releasing text input |
| Existing project workflow | 163 | History9, object timing41, native poses70, project setup/reference39 and portrait export4 |

Logs: `output/packaged-0.12.0-{camera-reference,car-demo,demo-launch,project-workflow}.log`; all stderr files are empty. The active **Car follow** camera keeps a minimum normalized framing margin of **0.234** over every sampled frame. The vehicle stops at **10.012 seconds**, leaving approximately two seconds of stationary ending. Its dense transform keys are editable; no hidden live-tracking constraint is required. All scene geometry is procedural and no external model/motion assets are needed.

The same executable passes **38 interaction + 15 numeric + 14 clip-trim checks**, **21 scene-setting/placement + 27 appearance + 72 framing + 13 GPU pixel/depth checks**, and the rendered full-HD smoke test. Their logs are `output/packaged-0.12.0-{interaction,scene-settings,smoke}.log`, with empty stderr. PCK inventory confirms **567 source resources, 859 covers and 118 bundled poses**, with no missing files. Source responsive-layout checks pass 24 assertions, including 2560×1440 logical geometry.

Actual source UI probes verify the prominent **Camera background…** action, a compact nested file picker, expandable camera inspector controls with two independent file names, and the format-only 480×260 Project setup dialog. `CarDemoStartupUiProbe.gd` exercises the real `--demo=car-chase` argument and Space playback. The exported executable separately verifies the same demo-opening behavior through its actual File menu action. Evidence: `output/CameraBackgroundUiProbe-0.12.0.log`, `output/ProjectSetupUiProbe-0.12.0.log`, `output/demo-startup-ui-source-0.12.0.log`, their empty stderr files and the corresponding screenshots.

The portable package includes **Open car chase demo.cmd**, five example projects, the car-shot guide, eight full-HD proof frames, an overview and a complete 1280×720 / 25 fps MP4 preview. `BUILD-INFO.json` records the exact source commit and binary hashes. Packaging reads every ZIP entry for CRC validation and writes a SHA-256 sidecar. Windows x64 is the exercised platform.

## Historical 0.11.0 evidence

This revision makes paths and keyed transforms available to all objects, adds shared key timing curves, native animal pose editing, configurable project aspect/fps, editor-only image/video camera references and visible Undo/Redo controls. All app UI remains English. Project format **7** stores these fields; formats **1–6** remain migration inputs.

## Independent 0.11.0 Windows delivery

The source builds with **zero warnings and zero errors**. The independent exported Windows executable passes the combined **163-check** suite (`output/packaged-0.11.0-project.log`):

| Area | Checks | Evidence covered |
| --- | ---: | --- |
| History | 9 | Actual Undo/Redo buttons, enabled states, playback stop, Ctrl+Z, Ctrl+Shift+Z, Ctrl+Y and branch invalidation |
| Object motion and timing | 41 | Car path drawing/arrival keys, grouped XYZ transforms, all five modes, actual Bezier handle gesture and one Undo, camera lens/pose timing, reverse seeking and portable curve persistence |
| Native animal posing | 70 | All thirteen supplied rigs, Wolf viewport/keys/Undo/persistence/library, Horse and classic Fox IK/segment lengths, source-facing path evaluation preserving manual root turns |
| Project setup and camera references | 39 | All six preview/frustum aspects, 12/15/24/25/30/custom37 fps, format Undo/Redo, reference source bundling, custom fps reopen, real background/foreground pixels, camera gate and real MP4 seeking/offset/cache |
| Portrait shot export | 4 | Reference loaded during 288×512 / 9:16 export at 15 fps, three frames and all three MP4/PNG passes, FFprobe verification and exported RGB matching the clean still exactly |

Reference backgrounds render on a separate editor-only layer. GPU pixels verify that opaque foreground objects keep their original appearance, orbit mode excludes the reference and clean RGB exports are byte-identical with it enabled. Actual MP4 reference decoding is checked forward and backward using a two-color encoded video, including source-frame timing and end hold. Reference audio is not played. Cold seeks decode asynchronously; the displayed guide catches up to the requested frame without blocking scene manipulation. The frame cache is bounded to 24 entries.

The native pose test retains a real walk beneath corrections, verifies both reachable end-joint IK and moving middle joints with following children, and checks exact final bone poses after portable save/reopen. Saved native poses identify their matching catalog rig. Anatomical joint limits, generic cross-species retargeting and automatic four-foot contact constraints are outside this revision.

The same executable passes **31 full-shot export checks** at **1920×1080, 24 fps, 192 frames/eight seconds**, plus 21 scene-settings/placement + 27 appearance + 72 framing + 13 rendered scene/depth checks, 38 interaction + 15 numeric + 14 clip-trim checks, 55 correction + 13 pose-key checks, 71 rendered human manual-pose checks, 278 static-pose checks, 225 model/motion-library checks and the rendered full-HD smoke test. Logs: `output/packaged-0.11.0-{export,scene-settings,interaction,correction,manual-pose,pose,content,smoke}.log`. All nine packaged stderr files, including the combined project suite, are empty.

Independent source regressions retain **267 transform assertions**, **1,397 path assertions** and **24 responsive layout checks**. The final rendered UI probe operates the real Project setup dialog, nested image picker and 9:16 / 15 fps controls (`output/project-setup-ui-final-0.11.0.log`). Screenshots show the timing graph, native joint handles, compact project setup and portrait camera gate. The dialog is 520×570 logical pixels. At logical 2560×1440 the header stays 35 px and the play button 31 px.

The exported PCK inventory retains **567 sources, 859 covers and 118 bundled human poses**, with no missing resources. The portable package includes four example scenes, including `examples/keyed-car.previs`, validation logs/reports and representative exported media. `BUILD-INFO.json` records the exact source revision and binary hashes. Packaging reads every ZIP entry for CRC validation and writes a SHA-256 sidecar. Only Windows x64 has been exercised.

## Historical 0.10.0 evidence

This revision adds persistent scene display and object appearance settings, support-surface placement, and fifteen subject-relative framing presets. Existing full-shot export, synchronized depth/pose guidance and twenty-four camera movement presets remain in place. Ordinary dragging preserves Y; Shift transform handles retain unrestricted 3D adjustment. Application UI and authored messages are English. See README.md for output semantics and limits.

## Scene, appearance, placement and framing for 0.10.0 — source evidence

The integrated source builds with zero warnings and errors. Current source evidence comprises **20 scene-setting assertions in the headless run**, **21 in the rendered run**, **27 object-appearance/placement assertions** and **72 camera-framing assertions**. Evidence: `output/scene-settings-source-0.10.0.log`, `output/scene-settings-render-0.10.0.log` and `output/scene-settings-report.json`. These results are source/runtime checks; the final exported-package run is recorded separately after it executes.

Scene coverage includes background color, neutral-light brightness, ground visibility/height/opacity, global labels, validation and persistence. Appearance/placement coverage includes independent instance colors, original-material restoration, per-object/camera label state, real supporting-surface queries, evaluated posed bounds, seated pelvis/thigh support and saved state. Labels use editor layer 2 and remain excluded from rendered exports.

The source GPU suite additionally passes **13 actual image/depth assertions**. Full-HD active-camera pixels verify two chosen background colors, fill brightness without a directional light, ground visibility and opacity, unchanged exports when editor labels are toggled, and the configured ground height in both color and measured camera-Z depth. Evidence: `output/scene-display-render-report.json`, `output/scene-settings-render-0.10.0.log` and its empty stderr file.

**CameraFramingProbe passes 72 assertions for all 15 types** (`output/camera-framing-probe.log`), including finite normalized composition, intended 16:9 subject-region containment, matching front/back/side direction, portrait-vs-wide scale, low cameras above support height, vertical top views, child-sized subjects, rotated subjects, quadruped bounds, over-shoulder matching, invalid-ID atomicity, application-channel reset and unchanged mocap. The previous **CameraMoveProbe passes 124 assertions** (`output/camera-move-regression-framing.log`).

The actual rendered camera library contains all fifteen framing cards. Its UI probe selects Front wide on the chosen subject and renders both the application and a contact sheet from the original live vector cards. Evidence: `output/camera-framing-ui.log`, `output/camera-framing-ui-err.log` (zero bytes), `output/camera-framing-library.png` and `output/camera-framings-contact.png`. The last contact sheet includes the final waist-up medium/profile illustrations.

Project format **6** stores scene display and appearance data. Versions 1–5 remain migration inputs. Framing/placement operate on existing transforms and keep source motion and keyed pose corrections intact. Placement positions the evaluated support point; it is not a body-contact or animation foot-locking solver.

## Independent 0.10.0 Windows delivery

The exported executable passes **21 scene-setting/placement checks, 27 appearance checks, 72 framing checks and 13 GPU image/depth checks**. The separate rendered application probe operates the actual scene controls and object inspector, including background, brightness, ground opacity, color, rename and Place on ground. Evidence: `output/packaged-0.10.0-scene.log`, its empty stderr file, `output/scene-settings-ui-0.10.0.log` and `output/scene-settings-ui-0.10.0.png`.

The same executable passes **31 whole-shot export checks** at **1920 × 1080, 24 fps and 192 frames / eight seconds**, with all three H.264 videos independently inspected by FFprobe and matching Color/Depth/Pose PNG sequences. Regression runs pass 38 workflow + 15 numeric + 14 clip-trim checks, 55 correction + 13 pose-key timeline checks, 71 rendered manual-pose checks, 278 static-pose checks, 225 model/motion checks and the rendered full-HD smoke test. Logs: `output/packaged-0.10.0-{export,workflow,corrections,manual,pose,content,rendered-smoke}.log`. All eight packaged stderr logs are empty.

The independent PCK inventory confirms **567 source files, 859 covers and 118 poses**, without missing resources (`output/package-inventory-0.10.0.log`). The portable package includes validation reports, actual UI images, representative exported frames/videos and the three portable example scenes. `BUILD-INFO.json` records project format 6, the exact source commit, test counts and binary hashes. The packaging audit reads every ZIP entry to verify its CRC and writes a SHA-256 sidecar. Only Windows x64 has been exercised.

## Toolchain

- Godot **4.7.2 stable mono**, official build ed1daf0bf.
- C# targeting .NET 10; local SDK **10.0.402**.
- Rendered source checks use the Compatibility renderer on the development Windows machine.
- Godot locale and fallback locale are en.

## Historical whole-shot export and control passes for 0.9.0 — source evidence

The rendered source whole-shot suite passes **31 assertions**. Evidence: `output/shot-export-source-0.9.0.log` and `output/shot-export-report.json`. It exports a complete 8-second shot from **Camera B**, with 192 frames at 640×360/24 fps in color, depth and pose. Each H.264 MP4 is independently checked using ffprobe for codec, dimensions, frame count, rate and duration. The PNG sequences include frame 000191 and match the end-exclusive timestamp array. The fixture includes mocap, a keyed head correction, a path, animated camera keys and a native animal rig.

The suite checks exact pose projection through the exported camera, evaluated world joint coordinates, native topology, grayscale depth, colored pose pixels, changing rendered frames, restoration of time/camera/selection/materials/Undo, protection of an existing export folder, two full-HD PNG frames, MP4-only scratch cleanup, PNG-only output, and cancellation with an accurate partial manifest.

The separate real-GPU control-pass suite passes **17 assertions** (`output/control-pass-probe.log`). It checks actual surface depth, posed/native skinned animation, human guidance coordinates, foreground occlusion, native animal topology and end-exclusive sampling. These are graphics results, not headless substitutes.

The isolated real encoder API suite passes **8 assertions** using the pinned FFmpeg 9.0.2 runtime: H.264 dimensions/timing, completion progress, no overwrite, odd-size rejection, pre-cancellation, in-flight cancellation and partial cleanup, plus missing-input-frame rejection. The source fixture is under the ignored `.tools/encoder-probe/` directory. Runtime setup is reproducible with `tools/export/setup_ffmpeg.py --offline` after the verified archive is cached.

The Cameras library contains 24 original illustrated Basic/Aerial movement cards. Their runtime checks are recorded separately when executed; this section does not infer a pass from catalog size. Current 0.9.0 source evidence does **not** yet claim an independent exported-package pass. The final delivery audit adds that result after the actual executable has run.

## Historical regression evidence

The versioned sections below retain previous tested behavior and provenance. Earlier free-Y ordinary dragging and still-only export descriptions are historical; the 0.9.0 workflow and output definitions are given in README.md.

## Unified workflow and correction layers for 0.8.0 — source evidence

The new integrated source builds with zero warnings and errors. The current correction suite passes **55 assertions**, and the actual correction timeline passes **13 assertions**. The revised interaction suite passes **38 assertions**, invoking **15 precision-number checks** and **14 motion-trim checks**. Static-pose, model/motion library and desktop layout reruns pass **278**, **225** and **24** assertions respectively. This section records source execution; independent exported-executable results are added by the final delivery audit.

The revision verifies:

- One Arrange interaction selects and drags object bodies/boxes and cameras in the view plane; holding Shift adds the complete XYZ move/scale/rotation gizmo. Separate Select and Move toolbar modes are absent.
- Exactly five library sections remain: Models, Objects, Poses, Motions and Cameras. Human/animal models and prop/world assets use visible scrollable subgroups; camera moves are part of Cameras. The inspector shows a context and back control rather than parallel task tabs.
- Elbow IK solves upward and retains descendant local poses. Forearm/hand children follow the moved elbow; shin/foot children follow a moved knee instead of being fixed at their old endpoints.
- Manual pose edits create sparse additive local-quaternion and root-offset keys without removing or replacing mocap clips. The source assets, speed, clip timing, blends and base static pose remain intact when the editor is entered.
- First late edits get a neutral time-zero key; affected channels alone are written during a gesture. Quaternion interpolation, exact key evaluation, non-accumulating neutral/static/mocap playback, reverse seeking, source-facing path alignment and zero-correction behavior are tested.
- Pose-correction groups expand to keyed joint/root rows. Actual timeline selection, capture, retiming, collision handling, removal and Undo/Redo are exercised separately from motion clip trimming and object Transform channels.
- Scene format **5** embeds corrections and accepts formats **1–4**. Duplication and project save/reopen retain source motion and correction channels. Static library capture includes the visible corrected pose while the original actor continues using its source motion.

A rendered source UI run verifies a keyed head change while the mocap leg motion continues. The older manual editor compatibility fixture is being updated to assert preservation of live source data rather than the obsolete freeze-and-clear contract; it is not counted as a new pass until rerun.

## Previous interaction checks for 0.7.0

The integrated source builds with zero warnings and errors. `RunInteractionChecks` passes **31 application assertions**, and invokes **15 precision-numeric checks** plus **14 timeline-trim checks**. Evidence: `output/interaction-source-0.7.0.log` ends in `INTERACTION_OK checks=31 numeric=15 timeline=14`. The standalone precision and trim probes also pass. These are historical 0.7.0 source results; the new Arrange workflow supersedes the former Select/Move split.

- Shift switches a hand from Move to Rotate before pointer motion; releasing Shift during the drag retains the latched rotation until mouse release. Wrist orientation changes without moving the wrist position, and explicit Rotate selection survives reselecting that hand. W/E select Move/Rotate while posing.
- Shift-moved elbows and knees change their bend positions while retaining the hand/foot endpoint and fixed limb lengths.
- A visible camera body can be selected through actual viewport callbacks, including leaving pose mode. Camera Move can change height, and a complete Shift-in-Select gizmo exposes XYZ movement, axis scale cubes and rotation rings. Camera Y translation and rotation are exercised; one drag creates one undo action and remains active after Shift is released.
- Ordinary objects can be lifted with the Y arrow and scaled on a chosen axis. Path-driven vertical corrections leave the drawn curve unchanged.
- Alt+MMB zoom changes working-view distance without panning its orbit target.
- Real numeric arrow-area scrubbing stays fine and creates one undo action. Boundary tests cover a huge over-drag to both limits followed by an immediate opposite pixel, including sub-step resolution. Right-click does not jump to 1000; typed numbers/expressions and programmatic-value/text synchronization remain correct. Disabled fields and Escape cancellation are checked.
- Real timeline-widget IN trimming advances source offset by timeline delta times Speed and preserves both OUT values. A retargeted skeleton comparison proves the new source IN is actually played. Limits, loop state, reversible fade intersections, selected OUT handles through overlaps, Undo/Redo and handle tooltips are checked.

The report is `output/interaction-report.json`. Source probes: `scripts/Testing/PrecisionSpinProbe.cs`, `scripts/Testing/TimelineTrimProbe.cs`, and `scripts/PrevisInteractionChecks.cs`.

A rendered source UI probe also passes: the actual camera body is selected, its height changes by 0.35 m, a precision-field scrub changes the value by 0.006, and the full Shift transform gizmo is rendered. Evidence: `output/interaction-ui-0.7.0.log` and `output/interaction-ui-0.7.0.png`. Current source regression reruns pass 70 manual-pose, 278 static-pose, 225 content-library and 24 responsive-layout assertions. These source results do not yet claim a new portable-package run.

## Historical regression evidence (0.4–0.6)

The following sections retain prior verification and content provenance. Their versioned logs are historical evidence, not claims about the new 0.8.0 exported executable.

## Responsive layout

The actual integrated source, without test stubs, passed LayoutProbe with **24 checks**. Evidence: output/layout-0.6.0.log.

| Logical window | Header height | Play-button height | 3D viewport | Library / inspector |
| --- | --- | --- | --- | --- |
| 1280 × 800 | 35 px | 31 px | 721 × 529 | 198 / 286 px |
| 1920 × 1080 | 35 px | 31 px | 1343 × 776 | 216 / 286 px |
| 2560 × 1440 | 35 px | 31 px | 1967 × 1136 | 232 / 286 px |

Checks cover actual window/viewport resolution agreement, constant compact chrome sizes, work-area coverage, bounded inspector and viewport geometry, and compact library width. The layout no longer depends on stretching a fixed 1440 × 900 canvas.

The development renderer reports DPI 144. A 3840-pixel physical desktop width at that 150% scale corresponds to a 2560-pixel logical working width; these measurements are logical UI pixels, not a claim that Windows DPI is ignored.

## Source animation probes

The integrated C# source builds with **zero warnings and zero errors**. The source scene's rendered smoke run passes.

| Probe | Checks | Scope |
| --- | --- | --- |
| TransformLayerProbe | 267 | Position/Rotation/Scale channels, additive corrections, scale composition, angular interpolation, deterministic seeking |
| ActorPathProbe | 1397 | Arc-length paths, timed waypoint arrivals, holds, pauses, reverse seeking and geometry/timing changes |
| MotionTrackProbe | 29 | BVH source blends, continuous roots, source timing, in-place filtering, cache reuse and failure handling |
| NativeMotionTrackProbe | 64 | Native skeletal clip sampling, Fox cycles, crossfades, source timing, deterministic seeking and root filtering |
| LayoutProbe | 24 | Actual integrated desktop geometry at three resolutions |

The BVH checks include the genuine recorded CMU walk and the separate original synthetic test motion. The native Fox checks use its supplied Walk, Run and Survey cycles; they do not assert that these are recorded animal mocap.

## Integrated layer/camera/library workflow

The scene-level workflow samples **17 points across a mocap crossfade**. At every sample it verifies:

- A static manual 90° yaw and an animated yaw correction remain above the evaluated path heading.
- Manual position offsets remain above the path position.
- The final body heading is taken from the blended pose, avoiding the previous source-facing reversal during a crossfade.

Additional source checks verify grouped scale keys after motion/path evaluation, reverse-seek determinism of the final transform, camera Object inspector editing and independent rotation/lens keys, unified object-list camera counts, native Fox Walk/Run sequencing, animal travel above the native blend, and serialization/restoration of transform/lens channels.

These tests exercise the evaluation order **source blend → path → final manual correction**, rather than independently applying source transforms after the manual layer.

## Scene and file checks

Core smoke checks retain BVH parsing, malformed-source handling, deterministic scrubbing, prepared-rig mapping, independent cameras, neutral/optional lighting, source asset bundling and full HD clean-frame rendering. Project format 4 adds embedded static poses to final transform channels and camera lens channels. Project formats 1–3 remain migration inputs. Earlier releases refuse format 4 instead of silently discarding poses on save.

Earlier tests of version 2 cover path timing persistence, source BVH bundling, last-clip deletion surviving restore and version 1 migration. Current source workflow also verifies the new transform and lens fields through scene restore.

The neutral lighting implementation remains a gray hemisphere with reflections and no active directional light by default. Its optional directional light reuses one node. It does not add a hidden default key light to recover contrast.

## Populated content and runtime validation

The catalog has **284 model entries and 457 motion cards**. It includes 255 new Kenney props, 12 new Quaternius rigged animals with 152 authored native clips, and 300 new recorded CMU human takes (about 85 minutes). Six human body variants, ten original procedural props, the original Fox and the original five motion cards remain available. Animal models include breed/color variants; they are not 12 distinct biological species.

- Every one of the **300 CMU BVHs** passes original-byte SHA-256, hierarchy/frame/channel validation and the actual `BvhMotion` / `RiggedActor` runtime. Each maps 31 animated source joints to 21 prepared bones. Six samples per take verify finite normalized poses, changing bones, deterministic seeking and in-place roots. Evidence: `output/content-human-validation.json` (300 passed, zero failures).
- All **255 static models and 12 new animal models** pass actual Godot GLTF import, nonempty mesh/bounds and material checks. A real GPU produces their covers. Evidence: `output/content-audit.json` and rendered contact sheets.
- All **152 animal native clips** resolve by exact imported animation name and animate real bones. Evidence: `assets/content/animals/validation.json`.
- **859 distinct PNG covers** match every catalog model/motion/pose ID. Cards initially load these images; source parsing and live skeletal previews initialize only on hover. Pages contain at most twelve cards.
- The integrated content workflow passes **225 assertions**, including representative metre-scale grounded props, all six humanoids, every new animal rig, compatible/incompatible drops, empty-ground actor creation, native bone motion, crossfades under paths/manual corrections, cache reuse, and portable save/reopen of identities, proportions, units, final transforms and bone poses. Evidence: `output/content-workflow-report.json` and `output/content-workflow-0.5.0.log`.
- A standalone resource inventory against the exported PCK confirms **567 unique new source files and all 859 covers**, with zero missing resources. Evidence: `output/package-inventory-0.5.0.log`; reproducible script: `tools/content/check_packaged_library.gd`.

CMU takes skip the conversion calibration frame and do not loop by default. Source BVHs are unchanged. Git attributes preserve their exact bytes. Recorded takes may contain multiple actions and need manual trimming. Scene length supports up to 600 seconds, including long recordings. Human and animal motion compatibility is explicit; universal animal retargeting and foot/contact solving remain unimplemented.

Provenance and terms are recorded in `LICENSES/CMU-MOTION-CONTENT.md`, `LICENSES/ANIMAL-CONTENT.md` and `LICENSES/PROP-CONTENT.md`. Original source notices are also copied into the portable package's `LICENSES/content/` directory. The legacy Fox attribution remains in `LICENSES/Fox-NOTICE.md`.

## Static-pose validation

The integrated source and independent rendered Windows executable validate **118 poses with 278 assertions** through `RunPoseLibraryChecks` / `PoseProbe`. Evidence: `output/pose-workflow-0.5.0.log` and `output/pose-workflow-report.json`. The format-4 checks include loading all three prior project versions. The checks cover:

- Every bundled pose has finite, normalized prepared-rig transforms and remains unchanged under forward/reverse scene-time evaluation.
- Empty-ground placement creates a human with no motion clip or BVH dependency; applying a pose to an existing figure retains body proportions and avoids a duplicate actor.
- Seated/lying figures use pose geometry, including a lowered pelvis and a horizontal lying body, rather than a standing selection/pick envelope.
- Source clips override stored static poses; removing the final clip restores the stored fallback. Clearing a pose retains active animation.
- Capturing a mocap frame preserves local bone rotations in a reusable source-independent snapshot. Saving a custom preset leaves the selected actor's source clips intact; tests remove only their own GUID-named temporary presets.
- Path placement, heading and final manual keys remain above the body pose. Duplication and project-format-4 save/reopen retain bone poses and final transforms. Older projects without pose fields remain valid inputs.

The original static-pose checks review contact geometry through rendered covers. Manual joint and IK editing is covered separately below; automatic chair/contact fitting and universal animal pose retargeting remain outside the scope.

## Previous 0.5.0 delivery verification

The independent portable executable is `build/Previs-0.5.0-Windows/Previs.exe`. Its content workflow uses the exported PCK and its bundled .NET runtime, including raw-safe model loading and project asset copies. The rendered packaged smoke verifies the previous layer/camera/path regressions and a clean full-HD camera export. Logs: `output/packaged-0.5.0-poses.log` (278 pose assertions), `output/packaged-0.5.0-content.log` (225 library assertions), and `output/packaged-0.5.0-render.log` (full-HD smoke). All three stderr logs are empty. A rendered source UI probe verifies the actual Poses tab and search narrowing to one Sit upright card, then restoring all 118 entries; evidence is in `output/pose-ui-probe.log` and `output/pose-library-ui.png`.

`BUILD-INFO.json` records source revision, catalog counts and executable/resource/managed-assembly hashes. The final portable ZIP is checked by reading all entries and verifying CRCs. Only Windows x64 has been exercised; no macOS/Linux runtime result is claimed. Current output remains active-camera PNG/JSON, with video/control-pass export outside this revision.

All **118 authored poses** were independently rendered with the actual rig and neutral studio environment. Their poses remain identical after a 100-second seek. `output/pose-content-validation.json` reports 118 passed, zero failures; the chair reference and contact sheets verify seated support, grounded feet and horizontal lying shapes. `samples/static-poses.previs` is a self-contained static scene example.

## Manual pose validation for 0.6.0

The source headless `RunManualPoseChecks` run passes **70 assertions**. Evidence: `output/manual-pose-source-0.6.0.log` and `output/manual-pose-workflow-report.json`. It exercises the actual rig and application editing callbacks. Its scope includes local head/torso rotations, all four hand/foot IK chains, fixed limb lengths and end orientations, attainable and fully folded/extended target limits, feet-pinned pelvis motion, finite/atomic invalid-input handling, scaled/rotated world-space edits, one Undo/Redo item per gesture, the viewport marker-drag route and real hand/foot mesh grabs through the scene viewport GuiInput signal (including visible geometry overlapped by other x-ray joint markers), current-frame mocap freezing, path-layer placement, reusable custom-preset XYZ pelvis offsets, duplication and project-format-4 save/reopen.

A real imported Kenney chair supplies a measured seat surface through a physics ray. The regression places the hips at that surface while retaining both foot positions and produces a clean full-HD chair reference on a rendering display. Its temporary custom library items use unique GUID IDs; cleanup removes only those items.

The real palm/foot-body drags are sent through the scene viewport `GuiInput` signal, outside their own joint markers. They verify cursor tracking, upper/lower/end joint changes, fixed limb lengths, unchanged scene-object placement and one Undo item. The fixture deliberately includes unrelated projected joint markers over visible hands, so the visible mesh must win the pick. The rendered source pass also verifies full-HD output, passing **71 assertions** with an empty stderr log (`output/manual-pose-render-0.6.0.log`). A separate rendered UI probe grabs the actual palm through scene `GuiInput` events and confirms that shoulder, elbow and wrist all change while the whole figure stays fixed; it also drags the head to turn it. Evidence: `output/manual-pose-ui.log` and `output/manual-pose-ui-after.png`. The precision fields remain collapsed during this direct manipulation.

## Previous independent 0.6.0 delivery

The self-contained Windows executable passes **71 manual-pose checks**, **278 static-pose checks**, **225 model/motion library checks**, and the rendered smoke test including clean full-HD export. Evidence: `output/packaged-0.6.0-{manual,poses,content,render}.log`; all four stderr logs are empty. The actual exported resource inventory confirms 567 bundled sources, 859 covers and 118 poses with zero missing files (`output/package-inventory-0.6.0.log`). LayoutProbe passes 24 geometry checks at logical 1280x800, 1920x1080 and 2560x1440.

The portable package contains `examples/manual-adjusted-pose.previs` with its own imported chair asset. `BUILD-INFO.json` records source revision, resource/executable/managed-assembly hashes and test counts. The ZIP is read back completely for CRC verification.

## Independent 0.7.0 delivery

The exported Windows executable passes **31 integrated interaction assertions, 15 precision-number assertions and 14 IN/OUT timeline assertions** in one rendered run. It also passes 71 rendered manual-pose checks, 278 static-pose checks, 225 model/motion library checks and the clean full-HD smoke render. Logs: `output/packaged-0.7.0-{interaction,manual,poses,content,render}.log`; all five stderr logs are empty. The exported resource inventory confirms 567 sources, 859 covers and 118 poses without missing files. `BUILD-INFO.json` records the exact source revision, binary hashes and counts. The portable ZIP is fully read back for CRC verification.

## Independent 0.8.0 delivery

The exported Windows executable passes **55 additive-correction checks plus 13 real pose-key timeline checks**, **38 unified-workflow checks plus 15 numeric and 14 clip-trim checks**, 71 updated manual-pose checks, 278 static-pose checks, 225 content-library checks and the rendered full-HD smoke test. Logs are `output/packaged-0.8.0-{corrections,workflow,manual,poses,content,render}.log`; all six stderr files are empty. The PCK inventory confirms 567 motion/model sources, 859 covers and 118 poses without missing files. `examples/keyed-pose.previs` includes its original mocap sources plus head/hand/hips correction keys and path/manual layers. Project format 5 preserves these tracks; older formats 1–4 load with an identity correction layer.

The camera movement probe passes **124 checks for all 24 presets** (`output/camera-move-probe-0.9.0.log`). The rendered library test verifies all cards and a lens-only Zoom in. Export dialog geometry is checked at 550x590 logical pixels so both Export and Cancel remain accessible (`output/export-ui-0.9.0.log`). The final whole-shot portable test uses 1920x1080 at 24 fps over eight seconds (192 frames), superseding the earlier 640x360 source fixture.

## Independent 0.9.0 delivery

The exported Windows executable passes **31 complete-shot export assertions** at **1920 x 1080, 24 fps, 192 frames / eight seconds**, exporting Color, Depth and Pose to three H.264 MP4 files and three PNG sequences. FFprobe independently verifies every video. Checks also cover active Camera B, exact frame times, joint projection, original scene/material/time/selection/Undo restoration, PNG-only export, MP4-only scratch cleanup, no overwrite, and cancellation. Evidence: `output/packaged-0.9.0-export.log` and the exported `shot-export-report.json`.

The same package passes 38 workflow + 15 numeric + 14 trim checks, 55 correction + 13 pose-key checks, 278 static-pose checks, 225 content checks and the clean full-HD smoke test. All six stderr logs are empty. Source GPU control-pass calibration passes 17 checks with clean stderr; 24 camera presets pass 124 runtime checks and rendered library interaction. The resource inventory has 567 sources, 859 covers and 118 poses with no missing files. `BUILD-INFO.json` records exact source and binary hashes. ZIP entries are fully read back for CRC verification.
