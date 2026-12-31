using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Cameras of the Cut workspace as pictures: those in the film first, the others by their folders.</summary>
public partial class GoPrevisApp
{
    sealed record CutCameraGroup(string Key, string Name, List<CameraEntry> Cameras);
    LineEdit? _cutCameraSearch;
    OptionButton? _cutCameraFolder;
    Label? _cutCameraTitle;
    ScrollContainer? _cutCameraScroll;
    CutCameraView? _cutCameras;
    int _cutCameraStamp;
    string _cutCameraFolderKey = "";
    readonly Dictionary<string, (int Key, ImageTexture Picture)> _cameraPictures = new(StringComparer.Ordinal);

    Control BuildCutCameraPanel()
    {
        _cutCameraTitle = Text("CAMERAS", 11, true); var add = CutButton("+ From view", NewCutCamera, true); add.TooltipText = "New camera where you are looking from now";
        _cutCameraSearch = new LineEdit { PlaceholderText = "Search cameras and shots…", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill }; _cutCameraSearch.TextChanged += _ => _cutCameraStamp = 0;
        _cutCameraFolder = new OptionButton { FitToLongestItem = false, ClipText = true, CustomMinimumSize = new Vector2(76, 0), TooltipText = "Show the cameras of one folder" };
        _cutCameraFolder.ItemSelected += i => { if (_refreshingCut) return; _cutCameraFolderKey = _cutCameraFolder.GetItemMetadata((int)i).AsString(); _cutCameraStamp = 0; };
        _cutCameras = new CutCameraView { App = this, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cutCameraScroll = new ScrollContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; _cutCameraScroll.AddChild(_cutCameras);
        var box = new VBoxContainer { Visible = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill }; box.AddThemeConstantOverride("separation", 5);
        foreach (var item in new Control[] { Row(_cutCameraTitle, Space(), add), Row(_cutCameraSearch, _cutCameraFolder), _cutCameraScroll }) box.AddChild(item);
        _cutCameraPanel = box; return box;
    }

    /// <summary>Folders of the scene tree. Cameras without a folder are kept together by how their names begin; the project does not change.</summary>
    List<CutCameraGroup> CutCameraGroups()
    {
        var used = _shots.Select(s => s.CameraId).Distinct().ToList(); var groups = new List<CutCameraGroup>();
        var inCut = used.Select(id => _cameras.FirstOrDefault(c => c.Id == id)).OfType<CameraEntry>().ToList(); if (inCut.Count > 0) groups.Add(new("cut", "In the cut", inCut));
        var rest = _cameras.Where(c => !used.Contains(c.Id)).ToList(); var names = SceneFolders.SortByName(_cameras.Where(c => FolderById(c.FolderId) == null).Select(c => (c.Id, c.Name))).ToDictionary(p => p.Id, p => p.Path[0], StringComparer.Ordinal);
        foreach (var folder in _folders.Where(f => f.ParentId == "" && f.Section == SceneFolders.Cameras))
        {
            var cameras = rest.Where(c => FolderById(c.FolderId) is { } own && SceneFolders.Inside(_folders, own.Id, folder.Id)).ToList(); if (cameras.Count > 0) groups.Add(new("fold:" + folder.Id, folder.Name, cameras));
        }
        var loose = rest.Where(c => FolderById(c.FolderId) == null).ToList();
        foreach (var same in loose.Where(c => names.ContainsKey(c.Id)).GroupBy(c => names[c.Id], StringComparer.OrdinalIgnoreCase)) groups.Add(new("name:" + same.Key, same.Key, same.ToList()));
        var others = loose.Where(c => !names.ContainsKey(c.Id)).Concat(rest.Where(c => FolderById(c.FolderId) is { } own && FolderChain(own).Last().Section != SceneFolders.Cameras)).ToList();
        if (others.Count > 0) groups.Add(new("other", groups.Count == 0 ? "Cameras" : "Other cameras", others));
        return groups;
    }
    void RefreshCutCameras()
    {
        if (_cutCameras == null) return;
        var stamp = new HashCode(); stamp.Add(_cutCameraSearch!.Text); stamp.Add(_cutCameraFolderKey); stamp.Add(_shot); stamp.Add(_currentShotId);
        foreach (var camera in _cameras) { stamp.Add(camera.Id); stamp.Add(camera.Name); stamp.Add(camera.FolderId); }
        foreach (var shot in _shots) { stamp.Add(shot.Id); stamp.Add(shot.CameraId); stamp.Add(shot.Name); }
        foreach (var folder in _folders) { stamp.Add(folder.Id); stamp.Add(folder.Name); stamp.Add(folder.ParentId); }
        int now = stamp.ToHashCode(); if (now == 0) now = 1; if (now == _cutCameraStamp) return;
        _cutCameraStamp = now; _cutCameraTitle!.Text = $"CAMERAS  {_cameras.Count}";
        foreach (string id in _cameraPictures.Keys.Where(id => _cameras.All(c => c.Id != id)).ToArray()) _cameraPictures.Remove(id);
        var groups = CutCameraGroups(); _refreshingCut = true;
        _cutCameraFolder!.Clear(); _cutCameraFolder.AddItem("All"); _cutCameraFolder.SetItemMetadata(0, "");
        foreach (var group in groups) { _cutCameraFolder.AddItem(group.Name); _cutCameraFolder.SetItemMetadata(_cutCameraFolder.ItemCount - 1, group.Key); }
        int chosen = groups.FindIndex(g => g.Key == _cutCameraFolderKey) + 1; if (chosen == 0) _cutCameraFolderKey = ""; _cutCameraFolder.Select(chosen); _refreshingCut = false;
        string search = _cutCameraSearch.Text.Trim(); bool Has(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);
        if (_cutCameraFolderKey != "") groups = groups.Where(g => g.Key == _cutCameraFolderKey).ToList();
        if (search != "") groups = groups.Select(g => Has(g.Name) && g.Key != "cut" ? g : g with { Cameras = g.Cameras.Where(c => Has(c.Name) || _shots.Any(s => s.CameraId == c.Id && Has(s.Name))).ToList() }).Where(g => g.Cameras.Count > 0).ToList();
        _cutCameras.Show(groups, search != "" || _cutCameraFolderKey != "", _cameras.Count <= 16);
    }
    /// <summary>What the pictures of cameras outside the film are made for: the scene as it is now, at the playhead.</summary>
    int CameraPictureKey(CameraEntry camera) => HashCode.Combine(_shotPictureVersion, camera.Id, _workingStateId, WholeFrame(_time), ProjectAspect);
    ImageTexture? CutCameraPicture(CameraEntry camera)
        => _shots.FirstOrDefault(s => s.CameraId == camera.Id) is { } shot && _shotPictures.TryGetValue(shot.Id, out var filmed) ? filmed.Picture : _cameraPictures.TryGetValue(camera.Id, out var picture) ? picture.Picture : null;
    List<CameraEntry> CamerasWithoutPicture() => !CutMode || _cutCameras == null ? new() : _cutCameras.InView().Where(c => _shots.All(s => s.CameraId != c.Id) && (!_cameraPictures.TryGetValue(c.Id, out var p) || p.Key != CameraPictureKey(c))).ToList();

    partial class CutCameraView : Control
    {
        public GoPrevisApp App = null!;
        const float Header = 26, Caption = 22, Gap = 6;
        List<CutCameraGroup> _groups = new();
        bool _allOpen, _openByDefault;
        readonly HashSet<string> _switched = new(StringComparer.Ordinal);
        readonly List<(CameraEntry Camera, Rect2 Box, string Label)> _cards = new();
        readonly List<(CutCameraGroup Group, Rect2 Box)> _headers = new();
        string _hover = "", _pressed = "";
        float _laidOutFor = -1;

        internal void Show(List<CutCameraGroup> groups, bool allOpen, bool openByDefault) { _groups = groups; _allOpen = allOpen; _openByDefault = openByDefault; Arrange(); }
        bool Open(CutCameraGroup group) => _allOpen || (_openByDefault || group.Key == "cut" || _groups.Count == 1) != _switched.Contains(group.Key);
        internal Rect2 CardBox(string cameraId) => _cards.FirstOrDefault(c => c.Camera.Id == cameraId).Box;
        internal Rect2 HeaderBox(string name) => _headers.FirstOrDefault(h => h.Group.Name == name).Box;
        internal IEnumerable<CameraEntry> InView()
        {
            var scroll = App._cutCameraScroll!; float top = scroll.ScrollVertical, bottom = top + scroll.Size.Y;
            return _cards.Where(c => c.Box.End.Y > top && c.Box.Position.Y < bottom).Select(c => c.Camera).Distinct();
        }
        public override void _Notification(int what) { if (what == NotificationResized && Math.Abs(_laidOutFor - Size.X) > .5f) Arrange(); else if (what == NotificationMouseExit && _hover != "") { _hover = ""; QueueRedraw(); } }
        void Arrange()
        {
            _laidOutFor = Size.X; _cards.Clear(); _headers.Clear(); float width = Math.Max(80, Size.X - 4), y = 0;
            int columns = width < 200 ? 1 : Math.Max(2, (int)(width / 190)); float card = (width - Gap * (columns - 1)) / columns, picture = MathF.Round(Math.Min(card / App.ProjectAspect, card * .75f));
            foreach (var group in _groups)
            {
                _headers.Add((group, new Rect2(0, y, Size.X, Header))); y += Header + 2; if (!Open(group)) continue;
                for (int i = 0; i < group.Cameras.Count; i++)
                {
                    var camera = group.Cameras[i]; string label = group.Key == "cut" ? camera.Name : SceneFolders.ShortName(camera.Name, new[] { group.Name });
                    _cards.Add((camera, new Rect2(i % columns * (card + Gap), y + i / columns * (picture + Caption + Gap), card, picture + Caption), label));
                }
                y += (group.Cameras.Count + columns - 1) / columns * (picture + Caption + Gap) + 4;
            }
            CustomMinimumSize = new Vector2(0, y); QueueRedraw();
        }
        public override void _Draw()
        {
            var font = GetThemeDefaultFont();
            if (_groups.Count == 0) DrawString(font, new Vector2(4, 20), "No camera matches.", HorizontalAlignment.Left, Size.X - 8, 12, new Color("8a8698"));
            foreach (var (group, box) in _headers)
            {
                bool open = Open(group), over = _hover == "group:" + group.Key; DrawRect(box, new Color(over ? "2b2934" : "222228"));
                float x = 12, m = box.Position.Y + Header / 2; var arrow = open ? new[] { new Vector2(x - 4, m - 2), new Vector2(x + 4, m - 2), new Vector2(x, m + 3) } : new[] { new Vector2(x - 2, m - 4), new Vector2(x + 3, m), new Vector2(x - 2, m + 4) };
                DrawColoredPolygon(arrow, new Color("a9a4ba")); float text = Math.Min(font.GetStringSize(group.Name, fontSize: 12).X, box.Size.X - 60);
                DrawString(font, new Vector2(24, m + 5), group.Name, HorizontalAlignment.Left, box.Size.X - 60, 12, new Color("e6e3ee")); DrawString(font, new Vector2(30 + text, m + 5), group.Cameras.Count.ToString(), HorizontalAlignment.Left, 40, 11, new Color("8a8698"));
            }
            foreach (var (camera, box, label) in _cards)
            {
                bool active = camera.Rig == App._shot, over = _hover == camera.Id; var picture = new Rect2(box.Position, new Vector2(box.Size.X, box.Size.Y - Caption));
                DrawRect(box, new Color(over ? "2d2b37" : "202026")); DrawRect(picture, new Color("131317"));
                if (App.CutCameraPicture(camera) is { } texture)
                {
                    var size = texture.GetSize(); float scale = Math.Min(picture.Size.X / size.X, picture.Size.Y / size.Y); var shown = size * scale; DrawTextureRect(texture, new Rect2(picture.Position + (picture.Size - shown) / 2, shown), false);
                }
                else DrawTextureRect(App.UiIcon("camera", new Color("55525f"), 26), new Rect2(picture.GetCenter() - new Vector2(13, 13), new Vector2(26, 26)), false);
                string numbers = string.Join(", ", App._shots.Select((s, i) => (s, i)).Where(p => p.s.CameraId == camera.Id).Select(p => p.i + 1)); float room = numbers == "" ? 0 : Math.Min(box.Size.X * .4f, font.GetStringSize(numbers, fontSize: 11).X + 10);
                DrawString(font, new Vector2(box.Position.X + 6, box.End.Y - 7), label, HorizontalAlignment.Left, box.Size.X - 10 - room, 11, new Color(active ? "f4f1fb" : "d2cedd"));
                if (room > 0) DrawString(font, new Vector2(box.End.X - room, box.End.Y - 7), numbers, HorizontalAlignment.Right, room - 6, 11, new Color(App.CurrentShot?.CameraId == camera.Id ? "c9b8ff" : "8a8698"));
                DrawRect(box, new Color(active ? "b7a5ee" : over ? "5a5669" : "3a3843"), false, active ? 2 : 1);
            }
        }
        CameraEntry? CardAt(Vector2 at) => _cards.FirstOrDefault(c => c.Box.HasPoint(at)).Camera;
        CutCameraGroup? GroupAt(Vector2 at) => _headers.FirstOrDefault(h => h.Box.HasPoint(at)).Group;
        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventMouseMotion motion)
            {
                var card = CardAt(motion.Position); string hover = card?.Id ?? (GroupAt(motion.Position) is { } group ? "group:" + group.Key : ""); if (hover == _hover) return;
                _hover = hover; TooltipText = card == null ? "" : card.Name + "\nClick to look through it, C cuts to it at the playhead. Double-click to use it in the current shot, or drag it onto any shot."; QueueRedraw(); return;
            }
            if (input is not InputEventMouseButton button) return;
            if (button.ButtonIndex == MouseButton.Right && button.Pressed && CardAt(button.Position) is { } target) { ShowMenu(target, button.Position); AcceptEvent(); return; }
            if (button.ButtonIndex != MouseButton.Left) return;
            var camera = CardAt(button.Position);
            if (button.Pressed)
            {
                _pressed = camera?.Id ?? "";
                if (camera != null && button.DoubleClick) { _pressed = ""; if (App.CurrentShot is { } shot) App.UseCameraInShot(shot, camera); else App.LookAtCutCamera(camera); }
                else if (camera == null && GroupAt(button.Position) is { } group && !_allOpen) { if (!_switched.Remove(group.Key)) _switched.Add(group.Key); Arrange(); }
            }
            else { if (camera != null && camera.Id == _pressed) App.LookAtCutCamera(camera); _pressed = ""; }
            AcceptEvent();
        }
        public override Variant _GetDragData(Vector2 at)
        {
            if (CardAt(at) is not { } camera || App.IsBusy) return default;
            _pressed = ""; if (GetViewport().GuiIsDragging()) SetDragPreview(CreateLibraryDragPreview(camera.Name, App.CutCameraPicture(camera) ?? (Texture2D)App.UiIcon("camera", new Color("c3aeff"), 26)));
            return new Godot.Collections.Dictionary { ["cut_camera"] = camera.Id };
        }
        void ShowMenu(CameraEntry camera, Vector2 position)
        {
            if (App.OperationRunning()) return;
            var menu = new PopupMenu(); AddChild(menu); var shot = App.CurrentShot;
            menu.AddItem("Look through this camera", 0); menu.AddItem(shot == null ? "Use in the current shot" : "Use in shot " + (App._shots.IndexOf(shot) + 1), 1); menu.SetItemDisabled(1, shot == null);
            menu.AddItem("Cut to it at the playhead", 2); menu.SetItemDisabled(2, App._shots.Count == 0); menu.AddItem("New shot with this camera", 3); menu.AddSeparator(); menu.AddItem("Rename…", 4); menu.AddItem("Show in the scene", 5);
            menu.IdPressed += id =>
            {
                switch (id)
                {
                    case 0: App.LookAtCutCamera(camera); break;
                    case 1: if (App.CurrentShot is { } current) App.UseCameraInShot(current, camera); break;
                    case 2: App.LookAtCutCamera(camera); App.CutHere(); break;
                    case 3: App.LookAtCutCamera(camera); App.AddShot(); break;
                    case 4: App.OpenRenameDialog("cam:" + camera.Id); break;
                    case 5: App.ApplyWorkspacePreset("Set"); App.SelectCamera(camera); break;
                }
            };
            menu.PopupHide += menu.QueueFree; menu.Position = (Vector2I)(GetScreenPosition() + position); menu.Popup();
        }
    }
}
