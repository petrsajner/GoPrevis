using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    const string CameraBackgroundDirectory="camera_background";
    EditorFileLocations? _editorFileLocations;
    EditorFileLocations FileLocations
    {
        get
        {
            bool diagnostic=OS.GetCmdlineUserArgs().Any(argument=>argument.EndsWith("-test",StringComparison.Ordinal)||argument=="--test-ui");
            return _editorFileLocations??=new EditorFileLocations(ProjectSettings.GlobalizePath(diagnostic?"res://output/test-settings/file-locations.json":"user://settings/file-locations.json"));
        }
    }
    void RestoreBackgroundDirectory(FileDialog dialog,CameraEntry camera)
    {
        string? fallback=string.IsNullOrEmpty(camera.Reference.Path)?null:Path.GetDirectoryName(camera.Reference.Path);
        if(string.IsNullOrEmpty(fallback))fallback=OS.GetSystemDir(OS.SystemDir.Documents);
        string directory=FileLocations.DirectoryFor(CameraBackgroundDirectory,fallback);
        if(Directory.Exists(directory))dialog.CurrentDir=directory;
    }
    void RememberBackgroundDirectory(string? directory)=>FileLocations.Remember(CameraBackgroundDirectory,directory);
}
