# GoPrevis 0.22.0 Alpha - Fast 3D previs for AI video

The **0.31.6 development build** fixes two defects. Every open editor keeps a crash-recovery snapshot of its own. With two editors open, which is what you have when an external agent starts one beside yours, closing one used to delete the recovery snapshot of the other, an editor started beside one with unsaved work offered that work for recovery, and an editor started by opening a project file deleted the snapshot a crashed editor had left before it could offer it. A starting editor now offers only the snapshots of editors that are no longer running, one after another. The expanded Library fits beside the inspector; at the 1,100 px minimum window width, and in the Camera workspace at every width up to 1,920 px, it used to push the right edge of the header, the inspector and the timeline out of the window. It follows 0.31.5, in which an external agent keeps getting camera previews and inspection views while the editor window is minimized, a request the editor does not finish within 45 seconds ends with an error that names the tool, and a camera's background image or video shows behind the scene again. Before it, 0.31.4 fixed three editor defects: a shot camera no longer creeps by a few float bits every time the same frame is evaluated, which could change a pixel between two exports of one frame; `Ctrl+D` in the Graph duplicates each key on its own curve instead of pasting the copies into every displayed curve; and the Graph and the Dope sheet say why nothing was duplicated when the selection already reaches the last frame of the shot. Earlier, 0.31.3 removed the fixed scene-size caps: a project opens whatever it holds (the former 500-object, 100-camera and 10,000-camera-key refusals are gone), and AI Director plans, MCP `apply_edits` batches, paths, authored meshes, names, saved animations and scene archives no longer have count or size ceilings. Cameras, picking and depth export reach 4,000 m, and large sets stay responsive: static imported models build their collision shapes on first use, and Undo/Redo and agent edits keep unchanged models loaded. Before that, 0.31.0 delivered Pro-DCC Package 2 across every core subsystem (2D planar Move handles & center Uniform Scale gizmo, `Esc`/RMB mid-drag cancel, click-to-narrow multi-selection, batch Inspector transform/display/material editing, Outliner hierarchy visibility/lock propagation, multi-drag parenting & sibling reorder, `H`/`Shift+H`/`Alt+H` visibility & Solo/Isolate mode, exact parented-child animation math, Graph `Shift+Drag` axis lock, `F9`/`Shift+F9`/`Ctrl+Shift+F9` easing & `Ctrl+X` cut, Dope Sheet `Alt+Drag` & span-handle group retiming, one-click tangent & numeric key bar in both Graph and Dope Sheet, gold `◆` diamond toggle-remove, `Shift+Scrub` keyframe snapping, Pose Copy/Paste/Reset frame & animal L↔R mirroring, `My poses` Rename/Delete, interactive 3D path waypoint dragging & insertion, and coalesced Camera Pilot wheel undo) on top of the 0.30.0 Outliner/curve/Null overhaul, offline Windows Python setup, MCP server, and animated Blender/glTF export. [Windows workstation setup](docs/WINDOWS-INSTALLATION.md#python-environment) · [Agent workflows](docs/MCP-AGENT-GUIDE.md) · [AI Director](TECHNICAL-REFERENCE.md#ai-director)

The development build also exports complete animated shots to Blender, GLB and glTF and includes an MCP server for external agents. [Animated 3D export](docs/ANIMATED-3D-EXPORT.md) · [MCP connection and tools](docs/MCP.md) · [Windows installation](docs/WINDOWS-INSTALLATION.md)

**GoPrevis 0.22.0 Alpha** introduces a full property-curve animation editor (**Dope sheet + Value & Speed Graph + Clips**), shared timeline time window & navigator, **Work Area (In/Out)** looping and partial export, After Effects property shortcuts, reusable editable actions (**My animations**), **Object & Bone Parenting**, **Auto-save & crash recovery**, **Rule of thirds / Safe frames** guides, quick orthographic views (`Numpad 7/1/3/5/0`), **Normal / Instance Mask / 16-bit Depth / Auto-fit Depth / All-cameras** export, and optional **AI Director soft budget limits**. See the [release notes](docs/releases/0.22.0.md), [animation editor guide](docs/ANIMATION-EDITOR.md) and the [current English PDF manual](docs/GoPrevis-User-Guide-EN.pdf).

**Alpha release - under active development.** Features and workflows are still evolving. Feedback is welcome and will help shape the next versions.

**[Download Windows x64 (`0.22.0`)](https://github.com/petrsajner/GoPrevis/releases/download/v0.22.0-alpha/GoPrevis-0.22.0-Windows.zip)** · [English PDF manual for 0.31.6](docs/GoPrevis-User-Guide-EN.pdf) · [Release notes](docs/releases/0.22.0.md) · [All releases](https://github.com/petrsajner/GoPrevis/releases)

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

Each camera can have an image or video reference for viewport framing. Choose your aspect ratio, resolution and frame rate, including 12, 15, 24, 25 and 30 fps. Set the scene background, ground, object colors and lighting; add lights and shadows when needed.

Export any camera (or batch-export **All cameras**) over the full shot or active **Work Area** as **MP4, PNG sequences, or both**, with synchronized **color, 8/16-bit depth (with Auto-fit), normal, instance mask and pose passes** for your external AI video workflow. Camera reference media and editing overlays stay out of the exported frames.

## Optional AI Director

Describe a complete shot or ask for a specific change. Add reference images or a top/side sketch to explain the layout. **AI Director can arrange the scene, assign motions, create paths and plan camera movement**, then rehearse proposals and inspect rendered previews before applying them.

The result is ordinary editable scene content. You can refine it manually, request another change or undo it.

![GoPrevis AI Director with a detailed street flyover shot description](docs/images/goprevis-ai-director.png)

*AI Director with a prepared street-shot description. The pictured request has not been submitted.*

**GoPrevis works fully without AI.** Scene building, posing, animation, camera work and exports require no API key and incur no AI usage fees. Only the optional AI Director uses your own provider API key and incurs provider charges.

## Built with Godot

GoPrevis is built with **Godot and C#**, using [Godot's support for Windows, macOS and Linux desktop projects](https://docs.godotengine.org/en/stable/tutorials/scripting/c_sharp/c_sharp_basics.html). The current release is built and tested for **Windows x64**. If there is interest, **macOS and Linux versions can be prepared from the same project**.

The Windows package is portable: extract the complete archive, keep its files together and launch **GoPrevis.exe**. You do not need to install the Godot editor or a .NET SDK. The interface is entirely English.

An **illustrated English PDF manual** and editable example projects are included, including the street flyover shown above. Opening, playing and manually editing an example makes no AI request.

Follow development and support my tools on [Patreon](https://www.patreon.com/c/PetrSajner). If you would use a macOS or Linux version, let me know.

Copyright Petr Sajner 2026.

## Source and development

The application uses Godot 4.7.2 .NET and .NET 10. See the [technical reference and build instructions](https://github.com/petrsajner/GoPrevis/blob/main/TECHNICAL-REFERENCE.md) for development setup and detailed behaviour.

Third-party engine, runtime and library content retain their respective licenses and credits. See [Third-party notices](THIRD-PARTY-NOTICES.md) and [LICENSES](LICENSES). Human mocap and authored animations are identified separately in the library.
