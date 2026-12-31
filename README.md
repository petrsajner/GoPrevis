# GoPrevis 0.22.0 Alpha - Fast 3D previs for AI video

Version **0.37.1** repairs the switch of MCP, which opened the preferences instead of showing what it did. The menu Tools is gone: **Scene** holds the states and checks of the scene, and one window, **Settings** (Ctrl+,), sets the mouse and the view, AI agents (MCP), AI Director, Blender and Python.

Version **0.37.0** lets AI Director build shots with the local model of Marvin, without a key and without a cost. People stand on flat soles and hold their heads up in every recorded motion; projects made before are straightened as they open.

Version **0.36.0** shows the film in a small window while you drag the time in Set and Animate; the button **Picture** or the key **M** opens and closes it. Curves zoom and pan freely in time and value, shortcuts belong to the panel under the mouse, and the wheel or Up/Down changes the digit behind the text cursor.

Version **0.35.0** has a new window with three workspaces: **Set** builds the scene, **Animate** moves it on one time axis, and **Cut** makes the film from the cameras. The scene tree has sections and folders, every control has one place, and the menu, the library and Export replace the doubled buttons. Agents and AI Director can change single shots and export the film. Depth, masks and pose are right where point lights cast shadows.

Version **0.34.6** gives new people the right left and right side and plays motions with the sides they were recorded with. People of older projects stay as they were made. The elbow stays out of the torso when a hand is close to the chest.

Version **0.34.5** adds **Reach**: say where a hand should be and when, and the arm follows. In the Pose panel, for agents, in the Python SDK and in AI Director.

Version **0.34.4** teaches **AI Director** groups, domes with editable values, followed points and hand-overs, and keeps parts in place when they change groups that move.

Version **0.34.3** keeps objects where they stand at the playhead when an agent disconnects a followed point or removes a moving group.

Version **0.34.2** lets an object **follow a point** of another one: a finial stays on the top of a dome while its height is dragged, without a script. [Python SDK](docs/PYTHON-SDK.md#a-dome-that-stays-editable)

Version **0.34.1** keeps the geometry of an independent copy when a script builds its set again, and a tooltip no longer stops the commands of an agent.

The **0.34.0 development build** adds a [Python SDK](docs/PYTHON-SDK.md) for modelling sets directly in the open editor, with smooth surfaces and sharp edges, groups, shared copies and later runs that keep manual changes. A dome stays editable by numbers in Properties, and **Scene > Check the set…** finds flickering floors, broken surfaces, overlaps and parts in the air.

Version **0.33.1** corrected the times of frames in out-of-date checks and the shadows of distant buildings.

Version **0.33.0** added the shot strip with playback and export of the whole cut, a film camera (sensors, depth of field, lens shift, film frame rates), sound on the time axis, props that change hands during a shot, import of calculated motion, safe replacement of models, named scene states with camera exceptions, and continuity checks.

Version **0.32.1** added a built-in **Streamable HTTP MCP** server hosted directly inside the running GoPrevis editor at `http://127.0.0.1:43900/mcp` (fallback ports `43900–43909`, `GET /health`, loopback-only `Host`/`Origin` protection, `Mcp-Session-Id` lifecycle, all 29 tools + 35 embedded help resources, zero background processes when closed, passive `goprevis-mcp.exe` stdio preserved). It builds on the **0.32.0** Anka production MCP & rendering suite (`GP-001`–`GP-007`): asynchronous multi-camera/multi-pass disk batch rendering (**`render_batch`**, **`get_render_batch_status`**, **`cancel_render_batch`**) with single-frame PNG support (no forced MP4), collision protection, resume via `skipCompleted`, 16-bit depth metre conversion and exact camera projection matrices; evaluated transform/bone/projection time-series sampling (**`sample_scene`**, inline or JSONL, no video render required); exact triangle raycasting, alpha-card transparency and pixel-exact ID visibility queries (**`query_visibility`**); portable sub-scene extraction with automatic dependency tracing and provenance (**`export_selection_project`**); standalone textured image panels (**`create_image_plane`**) and per-instance part hiding/material overrides (**`set_part_visibility`**, **`override_part_material`**) bundled cleanly into `.assets` in one Undo; clarified relative GLB path documentation (`09c_Oberon.glb`); and SHA-256 content deduplication for `.glb` assets in `AssetRuntimeCache` eliminating reload draw-order pixel differences across copied folders (`0` differing pixels across all 5 cameras on `09c_Mapa_Oberonu`). It builds on 0.31.7, 0.31.6, 0.31.5, 0.31.4, 0.31.3, Pro-DCC Package 2 (0.31.0), and the 0.30.0 Outliner/curve/Null overhaul. [Windows workstation setup](docs/WINDOWS-INSTALLATION.md#python-environment) · [Agent workflows](docs/MCP-AGENT-GUIDE.md) · [AI Director](TECHNICAL-REFERENCE.md#ai-director)

The development build also exports complete animated shots to Blender, GLB and glTF and includes an MCP server for external agents. [Animated 3D export](docs/ANIMATED-3D-EXPORT.md) · [MCP connection and tools](docs/MCP.md) · [Windows installation](docs/WINDOWS-INSTALLATION.md)

**GoPrevis 0.22.0 Alpha** introduces a full property-curve animation editor (**Dope sheet + Value & Speed Graph + Clips**), shared timeline time window & navigator, **Work Area (In/Out)** looping and partial export, After Effects property shortcuts, reusable editable actions (**My animations**), **Object & Bone Parenting**, **Auto-save & crash recovery**, **Rule of thirds / Safe frames** guides, quick orthographic views (`Numpad 7/1/3/5/0`), **Normal / Instance Mask / 16-bit Depth / Auto-fit Depth / All-cameras** export, and optional **AI Director soft budget limits**. See the [release notes](docs/releases/0.22.0.md), [animation editor guide](docs/ANIMATION-EDITOR.md) and the [current English PDF manual](docs/GoPrevis-User-Guide-EN.pdf).

**Alpha release - under active development.** Features and workflows are still evolving. Feedback is welcome and will help shape the next versions.

**[Download Windows x64 (`0.22.0`)](https://github.com/petrsajner/GoPrevis/releases/download/v0.22.0-alpha/GoPrevis-0.22.0-Windows.zip)** · [English PDF manual for 0.32.1](docs/GoPrevis-User-Guide-EN.pdf) · [Release notes](docs/releases/0.22.0.md) · [All releases](https://github.com/petrsajner/GoPrevis/releases)

**Build the scene, direct the action and frame the shot.** GoPrevis is a simple, straightforward tool for quickly turning a shot idea into an editable 3D scene and a moving camera view.

Its main purpose is to create **3D guide videos for AI video generation tools**. Plan the composition, spatial relationships, character movement and camera timing, then export synchronized control passes that communicate the shot you want to generate.

![GoPrevis 0.22.0 — 5 Synchronized AI Video Control Passes](docs/images/goprevis-022-passes.png)

*Five synchronized passes rendered from the same frame of `city-street-15s.goprevis`: Color, lossless 16-bit Depth (Auto-fit), view-space Normal, deterministic Instance Mask (with JSON legend) and Pose.*

![GoPrevis 0.22.0 Value Graph, Overview Time Navigator, Work Area and Composition Guides](docs/images/goprevis-022-animation-graph.png)

*Independent property curves in Value/Speed Graph, shared time navigator with amber Work Area In/Out loop handles, and editor-only Rule of thirds / Safe frames guides.*

## Build and animate your scene

- **People, animals and props:** arrange prepared characters, rigged animals, vehicles, furniture, buildings and other objects. Import your own GLB, glTF or FBX models.
- **A searchable motion library:** browse 558 human and compatible animal motions, with previews, filters, favorites and collections. Import BVH motion capture, trim clip beginnings and endings, sequence actions and blend transitions.
- **Paths and keyframes:** move a car around a bend or send a character along a curved route. Control arrival times, acceleration and deceleration, with automatic facing along the path and additional manual adjustments.
- **Poses and IK:** start from a ready-made pose, drag hands and feet to fit a chair or an interaction, and save your own poses. Animate head turns and gestures as corrections above existing motion.

![GoPrevis expanded motion library with search, filters and human and animal motion previews](docs/images/goprevis-library.png)

*Search the library by action, actor or source, then drag a compatible motion onto a character.*

## Direct the camera and export the shot

Work with multiple cameras, framing presets and illustrated camera moves. Create smooth orbits, give a flying camera its own position and aim paths, or use live **Follow / Look at** to keep tracking a subject after its route changes.

Each camera can have an image or video reference for viewport framing. Choose your aspect ratio, resolution and frame rate, including 23.976, 24, 25, 29.97 and 30 fps. Set the scene background, ground, object colors and lighting; add lights and shadows when needed.

Build the edit in the shot strip: each shot is a camera and a part of the scene. Play the whole cut, export all shots at once, and hand over a storyboard PDF or an edit list (EDL). Choose the sensor, set depth of field and lens shift, and lay sounds on the time axis. Let a prop change hands during the shot, and import calculated motion from a file. Keep one shared set with a named state for each scene, replace a model without losing the work on it, and let GoPrevis check that what matters stays visible.

Export any camera (or batch-export **All cameras**) over the full shot or active **Work Area** as **MP4, PNG sequences, or both**, with synchronized **color, 8/16-bit depth (with Auto-fit), normal, instance mask and pose passes** for your external AI video workflow. Camera reference media and editing overlays stay out of the exported frames.

## Optional AI Director

Describe a complete shot or ask for a specific change. Add reference images or a top/side sketch to explain the layout. **AI Director can arrange the scene, assign motions, create paths and plan camera movement**, then rehearse proposals and inspect rendered previews before applying them.

The result is ordinary editable scene content. You can refine it manually, request another change or undo it.

![GoPrevis AI Director with a detailed street flyover shot description](docs/images/goprevis-ai-director.png)

*AI Director with a prepared street-shot description. The pictured request has not been submitted.*

**GoPrevis works fully without AI.** Scene building, posing, animation, camera work and exports require no API key and incur no AI usage fees. Only the optional AI Director uses your own provider API key and incurs provider charges.

**AI Director also runs on a local model.** Choose **Local · Marvin** and it uses the model that [Marvin](docs/WINDOWS-INSTALLATION.md#use-a-local-model) runs on your computer: no key, no cost, and the scene and its pictures stay on the computer.

## Built with Godot

GoPrevis is built with **Godot and C#**, using [Godot's support for Windows, macOS and Linux desktop projects](https://docs.godotengine.org/en/stable/tutorials/scripting/c_sharp/c_sharp_basics.html). The current release is built and tested for **Windows x64**. If there is interest, **macOS and Linux versions can be prepared from the same project**.

The Windows package is portable: extract the complete archive, keep its files together and launch **GoPrevis.exe**. You do not need to install the Godot editor or a .NET SDK. The interface is entirely English.

An **illustrated English PDF manual** and editable example projects are included, including the street flyover shown above. Opening, playing and manually editing an example makes no AI request.

Follow development and support my tools on [Patreon](https://www.patreon.com/c/PetrSajner). If you would use a macOS or Linux version, let me know.

Copyright Petr Sajner 2026.

## Source and development

The application uses Godot 4.7.2 .NET and .NET 10. See the [technical reference and build instructions](https://github.com/petrsajner/GoPrevis/blob/main/TECHNICAL-REFERENCE.md) for development setup and detailed behaviour.

Third-party engine, runtime and library content retain their respective licenses and credits. See [Third-party notices](THIRD-PARTY-NOTICES.md) and [LICENSES](LICENSES). Human mocap and authored animations are identified separately in the library.
