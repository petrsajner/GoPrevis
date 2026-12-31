# Export an animated shot to Blender or glTF

Open your shot and choose **File → Export animated 3D scene**. Choose a format and a destination filename.

| Format | When to use it |
| --- | --- |
| **Blender scene (.blend)** | Open the file directly in Blender to continue lighting, rendering or editing the animation. GoPrevis uses Blender 4.5 LTS or newer to create this file. If prompted, select Blender's executable. GoPrevis remembers the path. Change it in **Settings > Blender & Python**. |
| **Binary glTF (.glb)** | Deliver a single binary glTF 2.0 asset with geometry, materials, textures, cameras and animation. This export works directly from GoPrevis. |
| **glTF (.gltf)** | Deliver the JSON form of glTF 2.0 with embedded binary data so the file can travel on its own. |

## Play the result in Blender

Use **File → Open** for a `.blend` file. The scene uses the GoPrevis project resolution, frame rate, active camera and playback range. Press **Numpad 0** for the camera view and **Space** to play. For a `.glb` or `.gltf` file, use Blender's **File → Import → glTF 2.0** importer. Other applications can also import these formats.

Export samples the full shot from zero at the project's frame rate. The first image is frame 1 in the Blender scene. For example, an 18.5-second project at 24 fps has 444 display frames. If you want the exported motion to have more or fewer samples, set the shot FPS before exporting.

Object animation, camera paths, Follow, Look at, parenting and rig poses are evaluated in GoPrevis. The interchange files carry the resulting motion as animation channels. Rigged characters include their skeletons. The original GoPrevis project retains the editable paths, controller settings, source motion timing and correction layers. Save a **scene archive** alongside the export when you also want those original controls and source files.

The active camera and playback settings are applied by the Blender scene converter. It also sets the sensor width, lens shift and depth of field of each camera, with their changes over time. glTF readers differ in their support for animated camera and material parameters. Use the native Blender scene to preserve those settings in Blender. Camera background images and videos used as viewport framing references remain available in the [scene archive](SCENE-ARCHIVE.md).

## Export from an MCP client

Read `get_scene` to get a current revision. Call `export_animated_scene` with that revision and an unused absolute local output path. Save its `jobId` and poll `get_scene_export_status`. The file is ready when the state is `completed`. Use `cancel_scene_export` with the same ID to cancel a running job. Exporting leaves the source project at its original playhead position.
