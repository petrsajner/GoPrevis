# GoPrevis 0.36.0 Alpha

After extracting the ZIP, use **Tools → Python environment…** to install the included private Python, NumPy and Pillow when you need external modeling or texture scripts. The environment is created at the current location. If you move the portable folder later, run the environment check and repair it there. [Python environment](docs/WINDOWS-INSTALLATION.md#python-environment)

AI Director and local MCP clients can inspect a scene from a temporary camera, examine imported mesh parts and materials, copy modeled details, extrude new profiles and build custom triangle meshes for scenery. Use **Edit current scene** in AI Director to extend an existing set.

AI Director offers GPT-6.2 Astra, GPT-6.2 Sol, Claude Fable 5.2 and Gemini 4 Neon, with GPT-6 Luna, Claude Haiku 5.5 and Gemini 3.8 Flash under **Budget**. **Browse models…** opens a searchable OpenRouter directory. Select a model by name to use it for new requests. **Local · Marvin** uses the model Marvin runs on your computer, without a key or a cost.

This is an alpha development build. Extract the complete archive and launch **GoPrevis.exe**. Keep the executable, PCK, runtime directory and tools together. Godot and the .NET SDK do not need to be installed.

The Windows setup executable installs GoPrevis with a Start menu shortcut. **File → Export scene archive…** saves an editable project and its assets in a single `.goprevispack` file. When GoPrevis is running, its embedded **Streamable HTTP MCP** endpoint listens on `http://127.0.0.1:43900/mcp` (zero background helper processes when GoPrevis is closed), while passive `stdio` (`goprevis-mcp.exe`) remains available for legacy clients. Control access in **Tools → Allow local AI agents (MCP)**. See the [installation guide](docs/WINDOWS-INSTALLATION.md), [archive format](docs/SCENE-ARCHIVE.md) and [MCP setup](docs/MCP.md).

## Try the animation system

To move a complete shot to Blender, choose **File → Export animated 3D scene → Blender scene (.blend)…**. Choose **Binary glTF (.glb)…** for a standalone interchange file. [Export guide](docs/ANIMATED-3D-EXPORT.md)

Open **examples/Animated properties.goprevis**, press Space, and select **Property box**. In the animation workspace, expand Transform / Position and select X or Y. Switch between **Dope sheet** and **Graph**, then choose **Value graph** or **Speed graph**. The axes have independent key times; rotation keeps full authored turns.

The example also contains a walking figure, an animated light, material color, camera lens and scene brightness. Edit source playback rate, object paths and additive body corrections using their own channels. The supplied car chase and street shots remain available as additional examples.

Open **GoPrevis-User-Guide-EN.pdf** for the illustrated English guide to this edition. **docs/ANIMATION-EDITOR.md** also provides a focused reference for controls, keyframes, curve handles, filtering, copy/paste and source-time animation.

Use the new overview navigator to zoom from a complete shot to individual frames. Wheel zooms time, Ctrl+wheel zooms graph values and Space+drag pans. P/R/S/T reveal Position/Rotation/Scale/Opacity; U shows keyed properties, UU modified properties and Shift adds or hides another property group. Edit → Timeline shortcuts opens the control reference.

Select an animated object or camera and use **Edit → Save animation to library…**. Your editable action appears in **Motions → My animations**. Apply it to a compatible selected target at the playhead, edit its keys and use **Update saved**, or Save as another action. Relative placement and original placement are available. Applying replaces only the destination's animation and is one Undo action.

## Included animation tools

- Independent XYZ transform and joint-correction channels.
- Shared time zoom, overview navigator and **Work Area (In/Out)** looping and export range (`B` / `N`, `Shift+B` / `Shift+N`, draggable `[` / `]` handles).
- Unified display of schema-14 property keys alongside legacy keys on the Clips timeline.
- **Object & Bone Parenting** (`ATTACH / PARENT`): attach props to other objects or specific human/animal rig bones with world-pose preservation and cycle protection.
- **Auto-save & crash recovery**: atomic background recovery snapshots every 90 s while unsaved changes exist, offered on launch after an unexpected exit.
- **Composition guides & quick orthographic views**: editor-only Rule of thirds and Safe frames overlays, plus `View` menu and `Numpad 7/1/3/5/0` views.
- Expanded synchronized AI video exports: **Color**, **8-bit or 16-bit Depth PNG** (with **Auto-fit** Near/Far), **Normal**, **Instance Mask** (with `segmentationLegend` in `manifest.json`), **Pose**, **Work area** range and **All cameras** batch export.
- Optional AI Director soft budget limits (`Max estimated USD` / `Max requests` in Connection) plus AI support for scalar `PropertyKeys` and object/bone `Parent` attachments.
- After Effects property-reveal shortcuts and keyable object opacity.
- Named editable user actions for objects, character actions and camera flights, with owned human mocap sources.
- Expandable property hierarchy; animated/selected/search/pinned filters.
- Value and signed-speed graphs with weighted Bezier handles and numeric Time/Value/Speed editing.
- Editable numeric property fields directly in Dope sheet and Graph, with precise scrubbing.
- Multi-key selection and group retiming across layers, Delete and Undo/Redo.
- Motion Duplicate / Copy / Paste, plus grey source handles showing unused recorded data and Fit source.
- Keyable lights, colors, visibility, camera and environment settings, paths and motion playback controls.
- Integrated mocap source time and additive body corrections.

Projects saved by this build use schema 14. Earlier projects load; application versions before 0.21 cannot open schema-14 projects. Use 0.22 or newer for editable library actions and object opacity, and Save project as to keep a separate copy when needed.

All manual scene, animation, camera and export tools work without an AI key. AI Director and the optional Vividia connection have their own settings. No paid AI request is made by opening or playing an example.

GoPrevis remains focused on previs. General mesh modeling, arbitrary rig creation, shape keys, expressions/drivers, simulation baking and a general NLA/constraint editor are outside this update.

Windows x64 build. English interface. Copyright Petr Sajner 2026. See THIRD-PARTY-NOTICES.md and LICENSES for the bundled engine, runtime and content notices.
