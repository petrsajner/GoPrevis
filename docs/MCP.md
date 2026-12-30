# Use GoPrevis from an MCP client

GoPrevis hosts a built-in **Streamable HTTP MCP** endpoint directly inside the running editor at **`http://127.0.0.1:43900/mcp`** (with fallback ports `43900–43909` when multiple GoPrevis windows are open). No separate background MCP helper stays alive when GoPrevis is closed, and no helper executable is locked during updates.

A passive local `stdio` helper (`goprevis-mcp.exe` / `GoPrevis.Mcp.exe`) also remains included for older stdio-only clients or offline help lookups with the editor closed.

## Connect (Streamable HTTP — recommended)

Start GoPrevis and keep **Tools → Allow local AI agents (MCP)** checked (enabled by default for this Windows account). You can copy the live URL via **Tools → Copy MCP HTTP URL** or a ready-to-paste client snippet via **Tools → Copy MCP client configuration**.

For **Codex** (`~/.codex/config.toml`), register the URL once:

```powershell
codex mcp add goprevis --url http://127.0.0.1:43900/mcp
```

For **Claude Code** (`~/.claude.json`), register the HTTP server once:

```powershell
claude mcp add --transport http goprevis http://127.0.0.1:43900/mcp
```

For **Antigravity** (`~/.gemini/config/mcp_config.json`) and other Streamable HTTP MCP clients:

```json
{
  "mcpServers": {
    "goprevis": {
      "url": "http://127.0.0.1:43900/mcp"
    }
  }
}
```

Endpoint details:
- **MCP JSON-RPC:** `POST http://127.0.0.1:43900/mcp` (`DELETE /mcp` closes a session, `GET /mcp` returns `405 Method Not Allowed`).
- **Health check:** `GET http://127.0.0.1:43900/health` reports the running version, PID, active port and `mcpUrl`.
- **Loopback security:** binds `127.0.0.1` only and rejects non-loopback `Host` or `Origin` headers with `403 Forbidden`.
- **Session lifecycle:** returns an `Mcp-Session-Id` header on `initialize` and responds with `404 Not Found` if a stale session ID is reused after GoPrevis restarts, prompting the client to re-initialize cleanly.

Turning off **Tools → Allow local AI agents (MCP)** stops both the HTTP listener and the passive named pipe immediately across this Windows account.

## Legacy stdio fallback (passive)

Windows Setup still installs `goprevis-mcp.exe` (`%LOCALAPPDATA%\Programs\GoPrevis\tools\mcp\goprevis-mcp.exe`) and `GoPrevis.Mcp.exe` for stdio-only clients or reading the embedded guide while GoPrevis is closed.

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

Advanced stdio clients may supply `--pid <PID>` to pin a specific editor or `--no-launch` to use an already running editor.

## Program guide and Python environment

Both transports expose all 33 tools (29 live scene/render tools plus 4 knowledge and environment tools) and all 35 embedded help resources:

- **get_python_environment** checks the private Python virtual environment belonging to this GoPrevis installation and returns the verified interpreter path plus the versions of NumPy, Pillow and the [goprevis SDK](PYTHON-SDK.md), which builds whole sets from a script. If it needs installation or repair, open **Tools → Python environment…** in GoPrevis.
- **get_program_guide** returns a topic index, machine-readable tool and operation names, and the recommended scene workflow.
- **search_program_help** finds relevant passages. **read_program_help** reads a topic in pages. The same material is available through standard MCP resources (`resources/list`, `resources/read`).
- Start with the **agent/recipes** topic for concrete examples of animating a door, walking around a corner and orbiting a target.

## Direct a scene

1. Call **get_scene**. The result identifies the editor process, `mcpUrl`, project, selection, camera, time, live scene revision and evaluated bounds. Closing GoPrevis closes the HTTP port; after relaunching GoPrevis, clients re-initialize automatically and call **get_scene** for a fresh revision.
2. To open an existing local project, call **open_project** with an absolute path and the current revision. If the current shot has unsaved work, use **save_project** for a named project or **save_project_as** for a new filename before switching. **save_project_as** creates a fresh native project or a self-contained archive.
3. Find assets with **search_library**, inspect actual animatable paths with **get_properties**, and submit a group of operations using **apply_edits**. A successful batch has one Undo step. Use **select_item**, **set_playhead** and **set_workspace** to change what the user sees; **set_workspace** opens Set, Animate or Cut, goes to a shot and opens the picture of the film or of the active camera.
4. Review the rendered shot with **preview_frame** at the moments that matter. The preview returns a PNG and restores the playhead. Use **undo_edit** for the latest MCP batch if needed.
5. Save explicitly. Time, selection, file changes or a different editor can invalidate a previous revision. Read the scene again before retrying an edit.

The editor window can stay minimized while an agent works: **preview_frame**, **inspect_view** and shot exports render the same pictures as with the window shown. A request the editor does not finish within 45 seconds ends with an error that names the tool and says whether the editor was still running it or had not reached it yet. After such an error, call **get_scene** before retrying an edit, because an operation that had already begun may still complete.

For set construction, **inspect_view** renders a temporary orthographic, reverse or perspective view anywhere in the scene. **inspect_object** reports mesh paths, surface materials, texture dimensions and measured bounds. **apply_edits** accepts **copy_geometry** to repeat a model or mesh and **extrude_profile** to build a new solid that can share an existing surface finish. **attach_object** and **release_object** hand a prop over at a time without a jump, **reach** brings a hand to an object or a place and bends the arm, and **import_motion** writes calculated motion from a file into a section of the shot; see [the agent guide](MCP-AGENT-GUIDE.md#hand-a-prop-over). **replace_model** puts a new version of a model in place of the old one and keeps everything that depends on it; **set_folder** and **remove_folder** keep the scene tree in folders; **dryRun** in **apply_edits** shows the effect of a batch without changing the scene. These objects can be placed, animated and saved through the same project tools.

Use **create_mesh** with local vertices, triangle indices and optional UV coordinates to author a custom 3D shape. `smoothAngle` smooths faces that meet at a smaller angle, `sharpEdges` keeps chosen edges sharp and `normals` takes ready ones. **replace_model** accepts the same geometry in place of a file, and **set_item** changes stored values of an object or a camera without adding keys. **create_group** makes a group and `parent` puts any new or existing object into one, **copy_object** copies an object or a whole group with a shared (`linked`) or its own model, and **create_shape** makes a dome whose numbers stay editable in Properties and through **set_item** `shape`. **follow_point** keeps one part of the position of an object on a named point of another, for example a finial on the top of a dome, and **unfollow_point** ends that. **check_scene** finds floors that flicker with the ground, broken meshes, overlaps, parts in the air and the narrowest place of a route. Whole sets are quicker to write with the [Python SDK](PYTHON-SDK.md). Use **create_image_plane** to build a self-contained textured panel in metres, and **set_part_visibility** / **override_part_material** to hide or re-texture a single mesh part on an instance in one Undo step without repacking the GLB. **import_glb**, **create_image_plane** and **override_part_material** take paths relative to the current saved project folder (for example `09c_Oberon.glb`), whereas **open_project** and **save_project_as** take absolute paths. **set_shot** changes the timeline duration, frame rate or resolution. **add_shot**, **edit_shot**, **split_shot** and **remove_shot** change one shot of the cut and **set_shots** replaces the whole list, **set_camera_optics** the sensor, lens shift and depth of field of a camera, and **set_sounds** the sounds on the time axis. **remove_item** removes an object or camera.

**preview_cut** shows the whole film at a glance, one picture for every shot through its own camera, and **preview_frame** takes a `shotId` or a `filmTime`. **export_cut** writes the edited film with its sounds, the storyboard PDF or the edit list; see [Cut the scene into shots](MCP-AGENT-GUIDE.md#cut-the-scene-into-shots).

For automated multi-camera production workflows, **render_batch** (with **get_render_batch_status** and **cancel_render_batch**) renders selected cameras, frame lists or intervals and passes (`color`, `depth`, `depth16`, `normal`, `segmentation`, `pose`) to disk with upfront revision/collision checks, single-frame PNG support without forcing MP4, resume via `skipCompleted` (which also renders depth, masks and pose of GoPrevis 0.33.0 to 0.34.6 again when a point light casts shadows), exact depth-to-metre formulas and per-frame camera projection matrices in `batch-manifest.json`. **sample_scene** evaluates exact world transforms (objects, bones and parts) and camera projections across timestamps or `[start, end)` intervals without rendering video (inline JSON or JSONL file). **query_visibility** projects world/object/bone points, traces first-hit rays against evaluated triangle geometry (including posed skeletons and alpha-cutout cards) and optionally measures pixel-exact visibility from an ID pass. **get_states** lists the states of the scene and compares them, **check_continuity** checks frame by frame that chosen points stay visible, and **find_outdated_renders** names the rendered pictures a later change made out of date; see [States of the scene](MCP-AGENT-GUIDE.md#states-of-the-scene). **export_selection_project** exports a subset of objects, cameras, lights and automatic parent/target dependencies into a standalone portable `.goprevis` + `.assets` or `.goprevispack` with source provenance (`sourceId` → `copyId`, `sourceRevision`) without modifying the source scene.

[Agent workflows and examples](MCP-AGENT-GUIDE.md) · [Python SDK](PYTHON-SDK.md) · [Animation editor](ANIMATION-EDITOR.md) · [Scene archives](SCENE-ARCHIVE.md)
