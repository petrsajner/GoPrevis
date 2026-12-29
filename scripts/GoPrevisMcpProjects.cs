using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis;

public partial class GoPrevisApp
{
    void RequireMcpProjectRevision(JsonObject args)
    {
        if (McpText(args,"expectedRevision") != McpDocumentRevision())
            throw new InvalidOperationException("The active project, selection or time changed. Read get_scene again.");
    }

    static string LocalProjectPath(string input)
    {
        if (!Path.IsPathFullyQualified(input) || input.StartsWith(@"\\",StringComparison.Ordinal) ||
            input.StartsWith("//",StringComparison.Ordinal) ||
            (OperatingSystem.IsWindows() && input.AsSpan(2).Contains(':')))
            throw new ArgumentException("Specify an absolute local project path.");
        string full=Path.GetFullPath(input);
        if (!full.EndsWith(".goprevis", StringComparison.OrdinalIgnoreCase) && !SceneArchive.IsArchive(full))
            throw new ArgumentException("Choose a .goprevis or .goprevispack file.");
        return full;
    }

    JsonObject McpProjectResult() => McpResult(new {
        project=ProjectDisplayName, projectPath=_projectPath, editorPid=System.Environment.ProcessId,
        revision=McpDocumentRevision(),unsaved=_projectDirty,selectedId=McpSelection,time=_time,
        missingFiles=MissingFiles().Select(file=>new{path=file.Path,usedBy=file.UsedBy,problem=file.Problem})
    });

    JsonObject McpOpenProject(JsonObject args)
    {
        RequireMcpProjectRevision(args);
        string path=LocalProjectPath(McpText(args,"path"));
        RefreshProjectDirtyState();
        if (_projectDirty)
            throw new InvalidOperationException("This window has unsaved changes. Save them or let the user finish before opening a different project.");
        if (!File.Exists(path)) throw new FileNotFoundException("Project not found.",path);
        string? selectedObject=_selected?.Data.Id, selectedCamera=_selectedCamera?.Id;
        double time=_time;
        bool playing=_playing;
        try
        {
            StopHistoryPlayback();
            LoadProjectFromPath(path);
            SetTime(0);
            _lastMcpUndoRevision=null;
            return McpProjectResult();
        }
        catch
        {
            Select(null);
            RestoreInteractionSelection(selectedObject,selectedCamera);
            SetTime(time);
            if (playing) SetPlaying(true);
            throw;
        }
    }

    JsonObject McpSaveProject(JsonObject args,bool saveAs)
    {
        RequireMcpProjectRevision(args);
        if (!saveAs)
        {
            if (string.IsNullOrEmpty(_projectPath)) throw new InvalidOperationException("Use save_project_as to name this scene.");
            SaveTo(_projectPath);
            return McpProjectResult();
        }
        string target=LocalProjectPath(McpText(args,"path"));
        string folder=Path.GetDirectoryName(target)!;
        string targetAssets=Path.ChangeExtension(target,".assets");
        bool archive=SceneArchive.IsArchive(target);
        if (File.Exists(target)||Directory.Exists(target)||!archive && (Directory.Exists(targetAssets)||File.Exists(targetAssets)))
            throw new IOException("Save As requires an unused project name and asset folder.");
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Choose an existing folder for Save As.");
        // Write beside the destination. A failed save leaves the new name available to retry.
        string stage=Path.Combine(folder,".goprevis-save-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string stagedFile=Path.Combine(stage,Path.GetFileName(target));
        string text;
        try
        {
            if (archive)
            {
                text=WriteSceneArchive(stagedFile,new(),out var packed);
                File.Move(stagedFile,target);RememberPackedAssets(target,packed);
            }
            else
            {
                text=WritePlainProjectDocument(Snapshot(),stagedFile,out var bundle);
                string stagedAssets=Path.ChangeExtension(stagedFile,".assets");
                Directory.Move(stagedAssets,targetAssets);
                try { File.Move(stagedFile,target); }
                catch { Directory.Move(targetAssets,stagedAssets); throw; }
                bundle.Remember(target);
            }
        }
        finally { TemporaryFiles.Remove(stage); }
        RebindSavedProjectHistory(_projectPath,target);
        _projectPath=target;
        MarkProjectClean(text);
        Status("Saved project: "+Path.GetFileName(target));
        return McpProjectResult();
    }
}
