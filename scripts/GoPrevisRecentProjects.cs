using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace GoPrevis;

/// <summary>Editor files that are not part of a project: recently opened projects and small JSON settings.</summary>
public partial class GoPrevisApp
{
    PopupMenu? _recentMenu;
    List<string>? _recentProjects;
    static string EditorSettingsFile(string name) => ProjectSettings.GlobalizePath((DiagnosticRun ? "res://output/test-settings/" : "user://settings/") + name);

    static T LoadEditorSettings<T>(string name) where T : new()
    {
        string path = EditorSettingsFile(name);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { GD.PushWarning("Could not read " + path + ": " + ex.Message); return new(); }
    }

    static void SaveEditorSettings<T>(string name, T value)
    {
        string path = EditorSettingsFile(name);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true })); File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { GD.PushWarning("Could not save " + path + ": " + ex.Message); }
    }

    List<string> RecentProjects => _recentProjects ??= LoadEditorSettings<List<string>>("recent-projects.json");

    void RememberRecentProject()
    {
        if (_projectPath == "") return;
        string path = Path.GetFullPath(_projectPath);
        if (RecentProjects.FirstOrDefault() == path) return;
        RecentProjects.RemoveAll(known => AssetLocator.Paths.Equals(known, path)); RecentProjects.Insert(0, path);

        SaveEditorSettings("recent-projects.json", RecentProjects);
    }

    void AddRecentProjectsMenu(PopupMenu file)
    {
        _recentMenu = new PopupMenu(); _recentMenu.AboutToPopup += FillRecentMenu;
        _recentMenu.IdPressed += id =>
        {
            if (id == 1000) { RecentProjects.Clear(); SaveEditorSettings("recent-projects.json", RecentProjects); return; }
            if (id < RecentProjects.Count) OpenRecentProject(RecentProjects[(int)id]);
        };
        file.AddSubmenuNodeItem("Open recent", _recentMenu, 900);
    }

    void FillRecentMenu()
    {
        _recentMenu!.Clear();
        for (int i = 0; i < RecentProjects.Count; i++)
        {
            string path = RecentProjects[i];
            _recentMenu.AddItem(Path.GetFileNameWithoutExtension(path) + "   ·   " + Path.GetDirectoryName(path), i);
            _recentMenu.SetItemTooltip(i, path);
        }
        if (RecentProjects.Count == 0) { _recentMenu.AddItem("No projects yet"); _recentMenu.SetItemDisabled(0, true); return; }
        _recentMenu.AddSeparator(); _recentMenu.AddItem("Clear this list", 1000);
    }

    void OpenRecentProject(string path)
    {
        if (OperationRunning()) return;
        if (!File.Exists(path))
        {
            RecentProjects.Remove(path); SaveEditorSettings("recent-projects.json", RecentProjects);
            Error("The project is no longer there and was taken off the list:\n" + path); return;
        }
        RequestProjectTransition(() => LoadProjectFromPath(path), "opening another project");
    }

    // ---- File windows ----

    /// <summary>The file window of Windows, with its own places, search and preview. Tests drive the window built into the engine.</summary>
    static bool SystemFileWindows => !DiagnosticRun && DisplayServer.HasFeature(DisplayServer.Feature.NativeDialogFile);

    /// <summary>Opens a file window. It starts in the given folder, or where a file for the same purpose was chosen last.</summary>
    void ChooseFile(string title, FileDialog.FileModeEnum mode, string[] filters, Action<string> action, Action? cancelled = null, string? directory = null, string file = "", string purpose = "files")
    {
        SetPlaying(false);
        _fileAction = path =>
        {
            FileLocations.Remember(purpose, mode == FileDialog.FileModeEnum.OpenDir ? path : Path.GetDirectoryName(Path.GetFullPath(path)));
            action(path);
        };
        _fileCancelled = cancelled; _fileDialog.Title = title; _fileDialog.FileMode = mode; _fileDialog.Filters = filters;
        _fileDialog.CurrentDir = !string.IsNullOrEmpty(directory) && Directory.Exists(directory) ? directory : FileLocations.DirectoryFor(purpose, ProjectDirectory ?? _fileDialog.CurrentDir);
        // The system window reads its starting folder and name while it opens.
        _fileDialog.CurrentFile = file;
        _fileDialog.PopupCentered(new Vector2I(900, 600));
        if (!_fileDialog.UseNativeDialog && file != "") _fileDialog.GetLineEdit().SelectAll();
    }

    string? ProjectDirectory => _projectPath == "" ? null : Path.GetDirectoryName(Path.GetFullPath(_projectPath));
}
