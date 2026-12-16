# Use GoPrevis from an MCP client

GoPrevis exposes the same local stdio command to every compatible agent. Register the server once in each client. The client can read the program guide with the editor closed. Its first live scene request starts GoPrevis if needed, or connects to an available editor.

## Connect

Windows Setup installs the command `goprevis-mcp.exe`. In the default installation its absolute path is `%LOCALAPPDATA%\Programs\GoPrevis\tools\mcp\goprevis-mcp.exe`. GUI clients can use that absolute path immediately. The original `GoPrevis.Mcp.exe` entry point works in both the installation and a portable export.

For **Codex**, run the following from PowerShell after installation:

```powershell
codex mcp add goprevis -- "$env:LOCALAPPDATA\Programs\GoPrevis\tools\mcp\goprevis-mcp.exe"
```

For **Claude Desktop** and other JSON-based clients, add this entry to the existing `mcpServers` object. Substitute your account name and installation folder. **Tools → Copy MCP client configuration** in GoPrevis also copies an entry with the actual absolute path.

```json
{
  "mcpServers": {
    "goprevis": {
      "command": "C:\\Users\\YourName\\AppData\\Local\\Programs\\GoPrevis\\tools\\mcp\\goprevis-mcp.exe",
      "args": []
    }
  }
}
```

Reload the client’s MCP configuration or restart that client after initial setup. Every subsequent GoPrevis launch uses the same registration. Local agent access is enabled by default. **Tools → Allow local AI agents (MCP)** changes the preference for this Windows account across open windows and future launches. Turning it off also prevents the helper from starting the editor for a live request. Offline documentation remains available.

## Work with the editor closed

Call **get_python_environment** to check the private Python installation beside the registered GoPrevis helper. If it is ready, use the reported venv interpreter path for local modeling or image-preparation scripts in a client with permission to run local processes. If it needs installation or repair, open **Tools → Python environment…** in GoPrevis.

- **get_program_guide** returns a topic index, machine-readable tool and operation names, and the recommended scene workflow.
- **search_program_help** finds relevant passages. **read_program_help** reads a topic in pages. The same material is available through standard MCP resources.
- The server includes every chapter of the English user guide distributed with this build. It also includes the animation editor, scene archive, animated export, installation and connection references, plus worked examples for agents.
- Start with the **agent/recipes** topic for concrete examples of animating a door, walking around a corner and orbiting a target.

## Direct a scene

1. Call **get_scene**. The result identifies the editor process, project, selection, camera, time, live scene revision and evaluated bounds. If several eligible windows are open, a new connection selects the recently active one. Closing that editor ends its GoPrevis MCP helper and stdio session. For further work, reconnect the registered server in your client and call **get_scene** for a fresh revision. Some clients reconnect automatically.
2. To open an existing local project, call **open_project** with an absolute path and the current revision. If the current shot has unsaved work, use **save_project** for a named project or **save_project_as** for a new filename before switching. **save_project_as** creates a fresh native project or a self-contained archive.
3. Find assets with **search_library**, inspect actual animatable paths with **get_properties**, and submit a group of operations using **apply_edits**. A successful batch has one Undo step. Use **select_item** and **set_playhead** to change what the user sees.
4. Review the rendered shot with **preview_frame** at the moments that matter. The preview returns a PNG and restores the playhead. Use **undo_edit** for the latest MCP batch if needed.
5. Save explicitly. Time, selection, file changes or a different editor can invalidate a previous revision. Read the scene again before retrying an edit.

The editor window can stay minimized while an agent works: **preview_frame**, **inspect_view** and shot exports render the same pictures as with the window shown. A request the editor does not finish within 45 seconds ends with an error that names the tool and says whether the editor was still running it or had not reached it yet. After such an error, call **get_scene** before retrying an edit, because an operation that had already begun may still complete.

For set construction, **inspect_view** renders a temporary orthographic, reverse or perspective view anywhere in the scene. **inspect_object** reports mesh paths, surface materials, texture dimensions and measured bounds. **apply_edits** accepts **copy_geometry** to repeat a model or mesh and **extrude_profile** to build a new solid that can share an existing surface finish. These objects can be placed, animated and saved through the same project tools.

Use **create_mesh** with local vertices, triangle indices and optional UV coordinates to author a custom 3D shape, **create_image_plane** to build a self-contained textured panel in metres, and **set_part_visibility** / **override_part_material** to hide or re-texture a single mesh part on an instance in one Undo step without repacking the GLB. **import_glb**, **create_image_plane** and **override_part_material** take paths relative to the current saved project folder (for example `09c_Oberon.glb`), whereas **open_project** and **save_project_as** take absolute paths. **set_shot** changes the timeline duration, frame rate or resolution. **remove_item** removes an object or camera.

For automated multi-camera production workflows, **render_batch** (with **get_render_batch_status** and **cancel_render_batch**) renders selected cameras, frame lists or intervals and passes (`color`, `depth`, `depth16`, `normal`, `segmentation`, `pose`) to disk with upfront revision/collision checks, single-frame PNG support without forcing MP4, resume via `skipCompleted`, exact depth-to-metre formulas and per-frame camera projection matrices in `batch-manifest.json`. **sample_scene** evaluates exact world transforms (objects, bones and parts) and camera projections across timestamps or `[start, end)` intervals without rendering video (inline JSON or JSONL file). **query_visibility** projects world/object/bone points, traces first-hit rays against evaluated triangle geometry (including posed skeletons and alpha-cutout cards) and optionally measures pixel-exact visibility from an ID pass. **export_selection_project** exports a subset of objects, cameras, lights and automatic parent/target dependencies into a standalone portable `.goprevis` + `.assets` or `.goprevispack` with source provenance (`sourceId` → `copyId`, `sourceRevision`) without modifying the source scene.

Advanced clients may supply `--pid <PID>` to pin a specific editor, or `--no-launch` to use an already running editor. Local transport uses a current-user named pipe and requires no model API key. A client can send scene data and camera previews to its model provider under that client's settings.

Closing the last MCP-enabled editor also ends waiting GoPrevis helpers that had only served documentation. A client can start a fresh helper for offline documentation at any time. Its saved registration continues to work across GoPrevis updates.

[Agent workflows and examples](MCP-AGENT-GUIDE.md) · [Animation editor](ANIMATION-EDITOR.md) · [Scene archives](SCENE-ARCHIVE.md)
