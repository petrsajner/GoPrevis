using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>The scene tree: sections, folders, names, dragging with the mouse and the place next to the library.</summary>
    async Task RunSceneTreeChecksAndQuit()
    {
        int checks = 0; void Check(bool value, string message) { Require(value, "Scene tree: " + message); checks++; GD.Print("PASS Scene tree: " + message); }
        async Task Settle(int frames = 4) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string root = Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/scene-tree-checks/run-" + Guid.NewGuid().ToString("N")[..10])); Directory.CreateDirectory(root);
        async Task Snap(string name) { await Settle(); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(root, name + ".png")); }
        Entry Item(string id) => _entries.First(e => e.Data.Id == id); string Parent(string key) => SceneOutlinerTree.KeyOf(_outlinerItems[key].GetParent());
        SceneFolderData Folder(string name) => _folders.First(f => f.Name == name); string Name(string key) => _outlinerItems[key].GetText(0);
        JsonNode Agent(params object[] operations) => JsonNode.Parse(McpEdit(new() { ["expectedRevision"] = McpDocumentRevision(), ["operations"] = JsonSerializer.SerializeToNode(operations) }, default)["content"]![0]!["text"]!.GetValue<string>())!;
        Vector2 Spot(string key, float height = .5f) { var area = _outliner.GetItemAreaRect(_outlinerItems[key]); return _outliner.GetGlobalRect().Position + new Vector2(90, area.Position.Y + area.Size.Y * height); }
        void Mouse(Vector2 at, bool down, bool ctrl = false, MouseButton button = MouseButton.Left) => GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at, CtrlPressed = ctrl, ButtonMask = down ? MouseButtonMask.Left : 0 }, true);
        void Move(Vector2 at, Vector2 by, bool held = false) => GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at, Relative = by, ButtonMask = held ? MouseButtonMask.Left : 0 }, true);
        async Task Click(string key, bool ctrl = false) { var at = Spot(key); Move(at, new(1, 0)); Mouse(at, true, ctrl); await Settle(1); Mouse(at, false, ctrl); await Settle(3); }
        async Task Drag(string from, string to, float height = .5f)
        {
            Vector2 a = Spot(from), b = Spot(to, height); Mouse(a, true); await Settle(1);
            for (int i = 1; i <= 8; i++) { Move(a.Lerp(b, i / 8f), (b - a) / 8, true); await Settle(1); }
            Mouse(b, false); await Settle(3);
        }
        try
        {
            GetWindow().Mode = Window.ModeEnum.Windowed; GetWindow().Size = new(3000, 1700); ShowCategory("Outliner"); await Settle(8); NewSceneCore();
            foreach (var entry in _entries.ToArray()) Agent(new { op = "remove_item", id = entry.Data.Id });
            void Box(string id, string name, float x) { var e = AddObject("box", new(x, .5f, 0), name); e.Data.Id = id; e.Node.SetMeta("entry_id", id); }
            Box("a", "02 | Throne | Window", 0); Box("b", "02 | Throne | Door", 2); Box("c", "02 | Throne | Lamp", 4); Box("d", "02 | Gate", 6); Box("e", "Divider 1", 8); Box("f", "Divider 2", 10); Box("g", "Divider 10", 12); Box("h", "Bench - old", 14);
            var person = AddObject("actor", new(0, 0, 3), "Anna"); person.Data.Id = "anna"; AddSceneLight("point_light"); string lamp = _selected!.Data.Id;
            string cameraA = _cameras[0].Id; AddCameraFromView(false); string cameraB = _cameras[1].Id; AddCameraFromView(false); string cameraC = _cameras[2].Id; RefreshObjects(); await Settle();

            // ---- Sections ----
            Check(Parent("obj:a") == "sec:set" && Parent("obj:anna") == "sec:characters" && Parent("obj:" + lamp) == "sec:lights" && Parent("cam:" + cameraA) == "sec:cameras", "things are listed by what they are");
            Check(_outliner.GetRoot().GetChildren().Select(SceneOutlinerTree.KeyOf).SequenceEqual(new[] { "sec:cameras", "sec:characters", "sec:set", "sec:lights" }), "cameras come first, not under hundreds of objects");
            Check(OutlinerItemCount == _entries.Count + _cameras.Count, "nothing is left out");

            // ---- Sorting by names ----
            string before = ProjectContentHash(); int sorted = SortIntoFoldersByName();
            Check(sorted == 7 && _folders.Select(f => f.Name).SequenceEqual(new[] { "02", "Throne", "Divider" }) && Folder("Throne").ParentId == Folder("02").Id, "names that begin alike make folders, also one in another: " + string.Join(", ", _folders.Select(f => f.Name)));
            Check(Parent("obj:d") == "fold:" + Folder("02").Id && Parent("obj:a") == "fold:" + Folder("Throne").Id && Parent("obj:h") == "sec:set" && Item("a").Data.Name == "02 | Throne | Window" && Name("obj:a") == "Window" && Name("obj:d") == "Gate" && Name("obj:g") == "Divider 10", "in a folder the row leaves out what the folder says, the name itself stays");
            Check(_outlinerItems["fold:" + Folder("02").Id].Collapsed && _outlinerItems["fold:" + Folder("02").Id].GetMeta("count").AsString() == "4", "new folders are closed and say how much is in them");
            Undo(); Check(_folders.Count == 0 && ProjectContentHash() == before && Parent("obj:a") == "sec:set", "one Undo takes the whole sorting back"); Redo(); Check(_folders.Count == 3 && Parent("obj:a") == "fold:" + Folder("Throne").Id, "and Redo brings it again");
            string throne = "fold:" + Folder("Throne").Id, two = "fold:" + Folder("02").Id, divider = "fold:" + Folder("Divider").Id;
            Select(Item("a")); Check(!_outlinerItems[two].Collapsed && !_outlinerItems[throne].Collapsed && _outlinerItems["obj:a"].IsSelected(0), "what is picked in the picture is shown in the tree");
            _outlinerItems[two].Collapsed = true; RefreshObjects(); Check(_outlinerItems[two].Collapsed, "a folder closed by hand stays closed when the tree is refreshed"); _outlinerItems[two].Collapsed = false; await Settle();

            // ---- Hide and lock ----
            var place = Item("a").Node.GlobalPosition; ToggleFolderHidden(Folder("02")); SetTime(1);
            Check(!Item("a").Shown && !Item("d").Shown && !Item("a").Node.Visible && Item("e").Shown && Item("a").Data.Visible && VisibilitySource(Item("a")) == "Hidden: folder 02", "hiding a folder hides everything in it and in its folders: " + VisibilitySource(Item("a")));
            ToggleObjectVisibility(Item("b")); ToggleFolderHidden(Folder("02")); Check(Item("a").Shown && !Item("b").Shown && !Item("b").Data.Visible, "what was hidden by itself stays hidden when the folder is shown"); ToggleObjectVisibility(Item("b"));
            ToggleFolderLocked(Folder("02")); Check(IsEffectivelyLocked(Item("a")) && !IsEffectivelyLocked(Item("e")) && !Item("a").Data.Locked, "locking works the same way"); ToggleFolderLocked(Folder("02"));
            ToggleFolderHidden(Folder("02")); ShowAllHiddenObjects(); Check(Item("a").Shown && !Folder("02").Hidden, "Show all hidden objects opens folders too");

            // ---- The mouse ----
            _outlinerItems[divider].Collapsed = false; await Settle(); await Click("obj:e");
            await Click("obj:e"); await Click("obj:f", true); Check(HasMultiObjectSelection && SelectedEntries().Count == 2, "Ctrl+click selects more rows");
            await Drag("obj:e", throne); Check(Item("e").Data.FolderId == Folder("Throne").Id && Item("f").Data.FolderId == Folder("Throne").Id && Item("g").Data.FolderId == Folder("Divider").Id && Item("e").Data.Parent == null, "both are dragged into a folder: " + _outliner.LastDropDiag);
            Check(Item("a").Node.GlobalPosition == place && Item("e").Node.GlobalPosition.IsEqualApprox(new(8, .5f, 0)), "nothing in the scene moves"); Check(SelectedEntries().Count == 2, "and they stay selected");
            await Drag("obj:h", "obj:g", .95f); Check(Item("h").Data.FolderId == Folder("Divider").Id && _entries.IndexOf(Item("h")) == _entries.IndexOf(Item("g")) + 1, "dropped below a row it goes after it, into the same folder: " + _outliner.LastDropDiag);
            await Drag("obj:h", "obj:g"); Check(Item("h").Data.Parent?.TargetId == "g" && Parent("obj:h") == "obj:g", "dropped on an object it is attached to it, as before");
            await Drag("obj:h", "sec:set"); Check(Item("h").Data.Parent == null && Item("h").Data.FolderId == null && Parent("obj:h") == "sec:set", "dropped on a section it leaves both");
            await Drag(divider, "sec:characters"); Check(Folder("Divider").Section == "characters" && Parent(divider) == "sec:characters" && Parent("obj:g") == divider, "a folder can be listed among the characters");
            await Drag(divider, two); Check(Parent(divider) == two && Folder("Divider").Section == "set", "and in another folder"); DropOnOutliner(new[] { two }, divider, 0); Check(Parent(two) == "sec:set", "but not in itself");
            await Click("cam:" + cameraB); await Click("cam:" + cameraC, true); Check(OutlinerTargets().Count == 2 && _selectedCamera!.Id == cameraC, "more cameras can be marked");
            NewFolderFromSelection(); await Settle(); var views = _folders[^1]; Check(views.Name == "New folder" && FolderCameras(views.Id).Count == 2 && Parent("fold:" + views.Id) == "sec:cameras" && _outlinerRenamingKey == "fold:" + views.Id && _outliner.GetChildren(true).OfType<Popup>().Any(p => p is not PopupMenu && p.Visible), "they get a new folder and its name is being written");
            await Snap("1-rename"); foreach (var editor in _outliner.GetChildren(true).OfType<Popup>().Where(p => p is not PopupMenu)) { var line = Descendants(editor).OfType<LineEdit>().First(); line.Text = "Views"; line.EmitSignal(LineEdit.SignalName.TextSubmitted, "Views"); }
            await Settle(); Check(views.Name == "Views" && Name("fold:" + views.Id) == "Views", "Enter in the row renames it");
            Undo(); Check(_folders[^1].Name == "New folder", "Undo takes the name back"); Redo(); views = Folder("Views");
            await Click("fold:" + views.Id); Check(_selected == null && _selectedFolderId == views.Id && _outlinerItems["fold:" + views.Id].IsSelected(0), "a folder can be selected by itself");
            ToggleFolderLocked(views); Check(CameraLocked(_cameras.First(c => c.Id == cameraB)) && SelectByKeyThenLocked(cameraB), "a locked folder locks its cameras"); ToggleFolderLocked(views);
            SelectFolder(views.Id); DeleteOutlinerSelection(); Check(!_folders.Contains(views) && _cameras.Count == 3 && Parent("cam:" + cameraB) == "sec:cameras", "Delete removes the folder and leaves what was in it"); Undo();

            // ---- The eye and the lock ----
            Move(Spot("sec:lights"), new(1, 0)); await Settle(2); int idle = _outlinerItems["obj:d"].GetButtonCount(0); Move(Spot("obj:d"), new(1, 0)); await Settle(2);
            Check(idle == 0 && _outlinerItems["obj:d"].GetButtonCount(0) == 2, "the eye and the lock come with the mouse");
            // Godot looks where the real mouse is before it takes a click on a button, so the test gives its signal.
            _outliner.EmitSignal(Tree.SignalName.ButtonClicked, _outlinerItems["obj:d"], 0, EyeButton, (int)MouseButton.Left); await Settle(3);
            Check(!Item("d").Data.Visible && _outlinerItems["obj:d"].GetButtonCount(0) == 2, "a click on the eye hides the object and the eye stays there"); ToggleObjectVisibility(Item("d"));
            var section = Spot("sec:lights"); Mouse(section, true); await Settle(1); Mouse(section, false); await Settle(2); Check(_outlinerItems["sec:lights"].Collapsed, "a click on a section closes it"); _outlinerItems["sec:lights"].Collapsed = false;

            // ---- Search, filter, shots ----
            _outlinerSearch!.Text = "throne"; RefreshObjects(); Check(_outlinerItems.ContainsKey("obj:c") && _outlinerItems.ContainsKey("obj:e") && !_outlinerItems.ContainsKey("obj:d") && !_outlinerItems.ContainsKey("sec:cameras"), "searching for a folder shows what is in it"); _outlinerSearch.Text = "";
            SelectCamera(_cameras.First(c => c.Id == cameraB)); AddShot(); await Settle(); Check(_outlinerItems["cam:" + cameraB].GetMeta("badge").AsString() == "1" && !_outlinerItems["cam:" + cameraA].HasMeta("badge"), "a camera says which shot it is in");
            SetOutlinerFilter("Cameras in the cut"); Check(OutlinerItemCount == 1 && _outlinerItems.ContainsKey("cam:" + cameraB), "the filter leaves only the cameras of the cut");
            Item("e").Data.Path.Enabled = true; SetOutlinerFilter("Animated"); Check(_outlinerItems.ContainsKey("obj:e") && !_outlinerItems.ContainsKey("obj:a"), "or only what is animated"); Item("e").Data.Path.Enabled = false; SetOutlinerFilter("All"); Check(OutlinerItemCount == _entries.Count + _cameras.Count, "All shows everything again");

            // ---- Saving, agents, export ----
            _outlinerItems[two].Collapsed = true; ToggleFolderHidden(Folder("Divider")); string file = Path.Combine(root, "tree.goprevis"), saved = ProjectContentHash(); SaveTo(file); NewSceneCore(); Check(_folders.Count == 0 && _outlinerItems.Keys.All(k => !k.StartsWith("fold:")), "a new scene has no folders"); LoadProjectFromPath(file); await Settle();
            Check(_folders.Count == 4 && Folder("Divider").Hidden && !Item("g").Shown && Parent("obj:a") == throne && _outlinerItems[two].Collapsed && _category == "Outliner" && !_layoutLibraryDock.Visible, "folders come back from the file, and an opened project starts with the tree, without the library");
            string now = ProjectContentHash(); _outlinerItems[two].Collapsed = false; Check(ProjectContentHash() == now, "opening a folder is no change of the project");
            Agent(new { op = "set_folder", id = "props", name = "Props", itemIds = new[] { "h", "g", cameraA } }, new { op = "set_folder", id = "small", name = "Small", parentId = "props", hidden = true }, new { op = "set_item", id = "a", folderId = "small" });
            var scene = JsonNode.Parse(McpScene(new())["content"]![0]!["text"]!.GetValue<string>())!; JsonNode Listed(string id) => scene["objects"]!.AsArray().First(o => o!["id"]!.GetValue<string>() == id)!;
            Check(Listed("h")["folderId"]!.GetValue<string>() == "props" && Listed("a")["hiddenBy"]!["by"]!.GetValue<string>() == "folder" && scene["folders"]!.AsArray().Any(f => f!["id"]!.GetValue<string>() == "small" && f["parentId"]!.GetValue<string>() == "props"), "agents make folders, fill them and read what hides an object");
            Agent(new { op = "remove_folder", id = "small" }); Check(Item("a").Data.FolderId == "props" && Item("a").Shown && _folders.All(f => f.Id != "small"), "and remove them");
            string wrong = ""; try { Agent(new { op = "set_folder", id = "props", parentId = "props" }); } catch (ArgumentException error) { wrong = error.Message; } Check(wrong.Contains("itself"), "an impossible place is said clearly: " + wrong);
            string part = Path.Combine(root, "part.goprevis"); McpExportSelectionProject(new() { ["expectedRevision"] = McpDocumentRevision(), ["path"] = part, ["objectIds"] = new JsonArray("e"), ["cameraIds"] = new JsonArray(cameraB) }); var subset = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(part))!;
            Check(subset.Folders.Select(f => f.Name).OrderBy(n => n).SequenceEqual(new[] { "02", "Throne", "Views" }), "an exported part takes along the folders it is in: " + string.Join(", ", subset.Folders.Select(f => f.Name)));

            // ---- Next to the library ----
            _tabs["Objects"].EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(_layoutTreeDock.Visible && _layoutLibraryDock.Visible && _layoutTreeDock.GetGlobalRect().End.X <= _layoutLibraryDock.GetGlobalRect().Position.X + 1 && _layoutRoot.Size.X <= GetViewportRect().Size.X + 1, $"the tree stays next to the open library: {_layoutTreeDock.Size.X:0} and {_layoutLibraryDock.Size.X:0}, view {_sceneContainer.Size.X:0}"); await Snap("2-library");
            Descendants(_layoutLibrarySection).OfType<Button>().First(b => b.Text == "✕").EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(!_layoutLibraryDock.Visible && _layoutTreeDock.Visible, "its cross closes the library"); await Snap("3-tree");
            GetWindow().Size = new(1920, 1080); await Settle(8); Check(_layoutTreeDock.Visible, "a small window keeps the tree"); ShowCategory("Models"); await Settle(); Check(!_layoutTreeDock.Visible && _layoutLibraryDock.Visible && _layoutRoot.Size.X <= 1281, "and has room for one of them"); await Snap("4-small");
            GD.Print($"SCENE_TREE_OK {checks} checks · {root}"); GetTree().Quit(0);
        }
        catch (Exception error) { GD.PrintErr("SCENE_TREE_FAILED " + error + " · " + root); GetTree().Quit(1); }

        bool SelectByKeyThenLocked(string id) { SelectByOutlinerKey("cam:" + id, false); return SelectedTargetLocked; }
    }
}
