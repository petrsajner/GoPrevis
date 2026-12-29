# Portable scene archives

Choose **File → Export scene archive…** to capture your current scene in one `.goprevispack` file. This includes edits in the open document. Save the archive on another drive, send it to a colleague, or keep it as a backup.

**Open in GoPrevis.** Use **File → Open project…** and select the archive. The title bar shows its name. You can edit the shot normally. **Save** and **Ctrl+S** update this archive. **Save project as…** creates a regular `.goprevis` project and its own `.assets` folder. Exporting a second archive copy leaves the current document selected.

GoPrevis stores imported models, their textures and buffers, source BVH clips, and each camera's reference images and videos in the archive. It includes disabled camera references as well. Native model animations travel with their model. Changes applied from a personal pose or animation library travel as scene data. Built-in objects and figures retain their editable GoPrevis type and parameters. The standard GLB snapshot also includes their visible geometry.

A referenced file that cannot be found is left out and named in the status bar; its object stays in the archive and **File > Missing files…** can find the file later. A glTF model whose own textures or buffers are missing stops the operation and the previously saved archive stays available. When opening an archive, GoPrevis verifies its file inventory and SHA-256 checksums, then makes a working copy of the assets in its local `archive-cache` user-data folder. Identical assets share cache storage across projects. This keeps reopened assets available to Undo and project recovery.

## Open in another program

For the full evaluated **animation**, use **File → Export animated 3D scene** and select Blender, GLB or glTF. [Animated scene export](ANIMATED-3D-EXPORT.md)

Open the archive with a ZIP tool, or give a copy the extension `.zip`. Extract **scene.glb** and import it into a program that reads glTF 2.0, such as Blender. The GLB captures visible geometry, materials, posed meshes and the shot cameras at the time of export. World coordinates use metres and Y up. Camera backgrounds are viewport references and are available separately in the archive.

For the animated shot, open **project.goprevis** with its adjacent **assets** directory in GoPrevis. This document preserves the timeline, animation controls, object hierarchy, camera movement and project settings. Applications implementing their own timeline importer can read the JSON and the associated GLB/BVH files. The interchange GLB is a single time sample.

## Version 1 layout

| Entry | Contents |
| --- | --- |
| `manifest.json` | Format and version, native document schema, scene and project entry names, snapshot time in seconds, coordinate system, and an inventory of entries with role, size and SHA-256. |
| `project.goprevis` | Editable native scene JSON. File references use relative paths under `assets/`. |
| `scene.glb` | Textured static interchange scene at the captured playhead time. |
| `assets/<sha256>.<extension>` | Original camera media, sounds and BVH files, and self-contained GLB models. The filename identifies the packaged bytes. |

Models already stored as self-contained GLB retain their original bytes. glTF models with external images or buffers are packed into GLB and references are updated. FBX models are converted to GLB through Godot's runtime importer and exporter. The archive itself has no entry-count or size caps; the project JSON is read as one in-memory text. Model limits follow glTF's GLB container size and a maximum 64 MiB JSON header.
