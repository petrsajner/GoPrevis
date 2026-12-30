using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    SceneOutlinerTree _outliner = null!;
    LineEdit? _outlinerSearch;
    Label? _outlinerHeaderLabel;
    MenuButton? _outlinerLockMenu;
    PopupMenu? _outlinerContextMenu;
    readonly Dictionary<string, TreeItem> _outlinerItems = new(StringComparer.Ordinal);
    readonly Dictionary<string, Texture2D> _uiIconCache = new(StringComparer.Ordinal);
    readonly HashSet<string> _outlinerCollapsedIds = new(StringComparer.Ordinal);
    bool _refreshingOutliner, _syncingFromOutliner, _outlinerSyncQueued;
    string _outlinerContextKey = "", _outlinerLastClickedKey = "";

    int OutlinerItemCount => _outlinerItems.Keys.Count(k => IsKind(k, "obj:") || IsKind(k, "cam:"));
    bool SelectedTargetLocked => (_selected != null && IsEffectivelyLocked(_selected)) || (_selectedCamera != null && CameraLocked(_selectedCamera));

    Texture2D UiIcon(string kind, Color color, int size = 14)
    {
        string key = $"{kind}:{size}:{color.ToHtml(true)}";
        if (_uiIconCache.TryGetValue(key, out var cached)) return cached;
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        void Put(int x, int y, float alpha = 1f)
        {
            if (x < 0 || y < 0 || x >= size || y >= size || alpha <= 0f) return;
            var dst = img.GetPixel(x, y);
            float sa = color.A * alpha;
            float oa = sa + dst.A * (1f - sa);
            if (oa <= 1e-5f) return;
            var blended = new Color(
                (color.R * sa + dst.R * dst.A * (1f - sa)) / oa,
                (color.G * sa + dst.G * dst.A * (1f - sa)) / oa,
                (color.B * sa + dst.B * dst.A * (1f - sa)) / oa,
                oa);
            img.SetPixel(x, y, blended);
        }
        void Rect(int x0, int y0, int w, int h, float alpha = 1f)
        {
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++) Put(x, y, alpha);
        }
        void StrokeRect(int x0, int y0, int w, int h, float alpha = 1f)
        {
            for (int x = x0; x < x0 + w; x++) { Put(x, y0, alpha); Put(x, y0 + h - 1, alpha); }
            for (int y = y0 + 1; y < y0 + h - 1; y++) { Put(x0, y, alpha); Put(x0 + w - 1, y, alpha); }
        }
        void Line(float x0, float y0, float x1, float y1, float alpha = 1f)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0)) * 2f));
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                Put((int)MathF.Round(Mathf.Lerp(x0, x1, t)), (int)MathF.Round(Mathf.Lerp(y0, y1, t)), alpha);
            }
        }
        void Circle(float cx, float cy, float r, bool fill, float alpha = 1f)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = MathF.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                    if (fill)
                    {
                        if (d <= r + 0.35f) Put(x, y, Math.Clamp((r + 0.35f - d) / 0.7f, 0f, 1f) * alpha);
                    }
                    else
                    {
                        float ring = MathF.Abs(d - r);
                        if (ring <= 0.85f) Put(x, y, Math.Clamp((0.85f - ring) / 0.75f, 0f, 1f) * alpha);
                    }
                }
        }

        switch (kind)
        {
            case "actor":
                Circle(size * 0.5f, size * 0.30f, size * 0.17f, true);
                Rect((int)(size * 0.25f), (int)(size * 0.55f), Math.Max(4, (int)(size * 0.50f)), Math.Max(3, (int)(size * 0.32f)));
                break;
            case "animal":
                Circle(size * 0.50f, size * 0.62f, size * 0.22f, true);
                Circle(size * 0.28f, size * 0.35f, size * 0.11f, true);
                Circle(size * 0.50f, size * 0.26f, size * 0.11f, true);
                Circle(size * 0.72f, size * 0.35f, size * 0.11f, true);
                break;
            case "light":
                Circle(size * 0.5f, size * 0.5f, size * 0.19f, true);
                Line(size * 0.5f, 1, size * 0.5f, size * 0.22f);
                Line(size * 0.5f, size * 0.78f, size * 0.5f, size - 2);
                Line(1, size * 0.5f, size * 0.22f, size * 0.5f);
                Line(size * 0.78f, size * 0.5f, size - 2, size * 0.5f);
                Line(2.5f, 2.5f, size * 0.32f, size * 0.32f, 0.85f);
                Line(size - 3.5f, 2.5f, size * 0.68f, size * 0.32f, 0.85f);
                Line(2.5f, size - 3.5f, size * 0.32f, size * 0.68f, 0.85f);
                Line(size - 3.5f, size - 3.5f, size * 0.68f, size * 0.68f, 0.85f);
                break;
            case "null":
                Line(size * 0.5f, 1, size * 0.5f, size - 2);
                Line(1, size * 0.5f, size - 2, size * 0.5f);
                Line(size * 0.5f, 3, size - 4, size * 0.5f, 0.85f);
                Line(size - 4, size * 0.5f, size * 0.5f, size - 4, 0.85f);
                Line(size * 0.5f, size - 4, 3, size * 0.5f, 0.85f);
                Line(3, size * 0.5f, size * 0.5f, 3, 0.85f);
                break;
            case "prop":
                StrokeRect(2, 3, size - 4, size - 5);
                Line(2, 3, size * 0.5f, 1);
                Line(size - 3, 3, size * 0.5f, 1);
                Line(size * 0.5f, 5, size * 0.5f, size - 3, 0.75f);
                break;
            case "camera":
                Rect(2, (int)(size * 0.32f), (int)(size * 0.52f), (int)(size * 0.42f));
                Line(size * 0.72f, size * 0.45f, size - 2, size * 0.28f);
                Line(size * 0.72f, size * 0.58f, size - 2, size * 0.74f);
                Line(size - 2, size * 0.28f, size - 2, size * 0.74f);
                break;
            case "folder":
                Rect(1, 3, size / 2 - 1, 3);
                Rect(1, 5, size - 2, size - 7);
                break;
            case "dots":
                for (int i = 0; i < 3; i++) Rect(2 + i * (size - 5) / 2, size / 2 - 1, 2, 2);
                break;
            case "eye_on":
                for (int x = 1; x < size - 1; x++)
                {
                    float u = (x - (size - 1) * 0.5f) / ((size - 2) * 0.5f);
                    float dy = MathF.Max(0, 1f - u * u) * (size * 0.28f);
                    Put(x, (int)MathF.Round(size * 0.5f - dy));
                    Put(x, (int)MathF.Round(size * 0.5f + dy));
                }
                Circle(size * 0.5f, size * 0.5f, size * 0.16f, true);
                break;
            case "eye_off":
                for (int x = 2; x < size - 2; x++)
                {
                    float u = (x - (size - 1) * 0.5f) / ((size - 4) * 0.5f);
                    float dy = MathF.Max(0, 1f - u * u) * (size * 0.24f);
                    Put(x, (int)MathF.Round(size * 0.5f - dy), 0.5f);
                    Put(x, (int)MathF.Round(size * 0.5f + dy), 0.5f);
                }
                Line(2, size - 3, size - 3, 2, 1f);
                break;
            case "lock_closed":
                Rect(3, (int)(size * 0.46f), size - 6, size - (int)(size * 0.46f) - 1);
                Circle(size * 0.5f, size * 0.38f, size * 0.21f, false);
                break;
            case "lock_open":
                StrokeRect(3, (int)(size * 0.48f), size - 6, size - (int)(size * 0.48f) - 1, 0.85f);
                Line(size * 0.35f, size * 0.48f, size * 0.35f, size * 0.25f, 0.85f);
                Line(size * 0.35f, size * 0.25f, size * 0.65f, size * 0.25f, 0.85f);
                break;
            case "cam_active":
                Circle(size * 0.5f, size * 0.5f, size * 0.34f, false);
                Circle(size * 0.5f, size * 0.5f, size * 0.18f, true);
                break;
            case "cam_inactive":
                Circle(size * 0.5f, size * 0.5f, size * 0.28f, false, 0.7f);
                break;
            case "rail_outliner":
                Rect(2, 2, 4, 3);
                Line(4, 5, 4, size - 3);
                Line(4, (int)(size * 0.50f), (int)(size * 0.62f), (int)(size * 0.50f));
                Rect((int)(size * 0.62f), (int)(size * 0.40f), 4, 3);
                Line(4, size - 3, (int)(size * 0.62f), size - 3);
                Rect((int)(size * 0.62f), size - 4, 4, 3);
                break;
            case "rail_models":
                Circle(size * 0.5f, size * 0.28f, size * 0.16f, true);
                Rect((int)(size * 0.24f), (int)(size * 0.52f), (int)(size * 0.52f), (int)(size * 0.34f));
                break;
            case "rail_objects":
                StrokeRect(3, 5, size - 6, size - 7);
                Line(3, 5, size * 0.5f, 2);
                Line(size - 4, 5, size * 0.5f, 2);
                Line(size * 0.5f, 7, size * 0.5f, size - 3);
                break;
            case "rail_scene":
                Circle(size * 0.5f, size * 0.45f, size * 0.18f, true);
                Line(size * 0.5f, 1, size * 0.5f, size * 0.20f);
                Line(2, size * 0.45f, size * 0.25f, size * 0.45f);
                Line(size * 0.75f, size * 0.45f, size - 3, size * 0.45f);
                Line(2, size - 3, size - 3, size - 3, 0.9f);
                break;
            case "rail_poses":
                Circle(size * 0.5f, size * 0.22f, size * 0.12f, true);
                Line(size * 0.5f, size * 0.35f, size * 0.5f, size * 0.65f);
                Line(size * 0.20f, size * 0.45f, size * 0.80f, size * 0.45f);
                Line(size * 0.5f, size * 0.65f, size * 0.28f, size - 2);
                Line(size * 0.5f, size * 0.65f, size * 0.72f, size - 2);
                break;
            case "rail_motions":
                Line(2, size * 0.72f, size * 0.45f, size * 0.28f);
                Line(size * 0.45f, size * 0.28f, size * 0.72f, size * 0.58f);
                Line(size * 0.72f, size * 0.58f, size - 2, size * 0.22f);
                Circle(size * 0.45f, size * 0.28f, 1.4f, true);
                Circle(size * 0.72f, size * 0.58f, 1.4f, true);
                break;
            case "rail_cameras":
                Rect(2, (int)(size * 0.34f), (int)(size * 0.54f), (int)(size * 0.38f));
                Line(size * 0.74f, size * 0.45f, size - 2, size * 0.30f);
                Line(size * 0.74f, size * 0.58f, size - 2, size * 0.72f);
                Line(size - 2, size * 0.30f, size - 2, size * 0.72f);
                break;
        }
        var tex = ImageTexture.CreateFromImage(img);
        _uiIconCache[key] = tex;
        return tex;
    }

    Control BuildSceneOutlinerSection()
    {
        var section = new VBoxContainer { CustomMinimumSize = new Vector2(180, 156), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        section.AddThemeConstantOverride("separation", 5);

        _outlinerHeaderLabel = Text("SCENE", 11, true);
        _outlinerHeaderLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill; _outlinerHeaderLabel.ClipText = true;

        MenuButton HeaderMenu(string text, string icon, string tip, Color back)
        {
            var menu = new MenuButton { Text = text, TooltipText = tip, FocusMode = FocusModeEnum.None, Flat = false };
            if (icon != "") menu.Icon = UiIcon(icon, new Color("d8d4e4"), 14);
            menu.AddThemeFontSizeOverride("font_size", 11);
            menu.AddThemeStyleboxOverride("normal", CompactStyle(back, 7, 3)); menu.AddThemeStyleboxOverride("hover", CompactStyle(back.Lightened(.12f), 7, 3)); menu.AddThemeStyleboxOverride("pressed", CompactStyle(back.Lightened(.12f), 7, 3));
            return menu;
        }
        _outlinerAddMenu = HeaderMenu("+ Add", "", "Add something to the scene", new Color("4a3d6b"));
        var add = _outlinerAddMenu.GetPopup();
        add.AddItem("People & animals…", 0); add.AddItem("Props & set…", 1); add.AddSeparator();
        add.AddItem("Camera from this view", 2); add.AddItem("Point light", 3); add.AddItem("Directional light", 4); add.AddSeparator();
        add.AddItem("Folder  (Ctrl+Shift+G)", 5); add.AddItem("Null / Pivot", 6);
        add.IdPressed += id =>
        {
            if (OperationRunning()) return;
            switch (id)
            {
                case 0: ShowCategory("Models"); break;
                case 1: ShowCategory("Objects"); break;
                case 2: AddCameraFromView(false); break;
                case 3: AddSceneLight("point_light"); break;
                case 4: AddSceneLight("directional_light"); break;
                case 5: NewFolderFromSelection(); break;
                case 6: AddNullHelper(); break;
            }
        };

        _outlinerLockMenu = HeaderMenu("", "dots", "Sort into folders, lock, unlock, show hidden", new Color("222228"));
        var lockPopup = _outlinerLockMenu.GetPopup();
        lockPopup.AddItem("Sort into folders by name", 5);
        lockPopup.AddItem("Collapse all", 6);
        lockPopup.AddItem("Expand all", 7);
        lockPopup.AddSeparator();
        lockPopup.AddItem("Lock environment / static props", 0);
        lockPopup.AddItem("Unlock all scene items", 1);
        lockPopup.AddSeparator();
        lockPopup.AddItem("Show all hidden objects (Alt+H)", 2);
        lockPopup.AddItem("Solo / Isolate selected (Shift+H)", 3);
        lockPopup.AddItem("Exit Solo / Isolate", 4);
        lockPopup.IdPressed += id =>
        {
            if(OperationRunning())return;
            switch (id)
            {
                case 0: LockEnvironmentObjects(); break;
                case 1: UnlockAllSceneItems(); break;
                case 2: ShowAllHiddenObjects(); break;
                case 3: ToggleIsolateSelected(); break;
                case 4: ExitIsolateMode(); break;
                case 5: SortIntoFoldersByName(); break;
                case 6: FoldWholeTree(true); break;
                case 7: FoldWholeTree(false); break;
            }
        };
        var headerRow = Row(_outlinerHeaderLabel, _outlinerAddMenu, _outlinerLockMenu); headerRow.AddThemeConstantOverride("separation", 4);
        section.AddChild(headerRow);

        _outlinerSearch = new LineEdit { PlaceholderText = "Search…", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(0, 24), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _outlinerSearch.AddThemeFontSizeOverride("font_size", 11);
        _outlinerSearch.TextChanged += _ => RefreshObjects();
        _outlinerFilterMenu = HeaderMenu("All ⌄", "", "Which part of the scene the tree lists", new Color("222228"));
        var filters = _outlinerFilterMenu.GetPopup();
        for (int i = 0; i < OutlinerFilters.Length; i++)
        {
            if (OutlinerFilters[i] == "") { filters.AddSeparator(); continue; }
            filters.AddRadioCheckItem(OutlinerFilters[i], i);
        }
        filters.IdPressed += id => SetOutlinerFilter(OutlinerFilters[(int)id]);
        filters.AboutToPopup += () => { for (int i = 0; i < filters.ItemCount; i++) if (!filters.IsItemSeparator(i)) filters.SetItemChecked(i, OutlinerFilters[filters.GetItemId(i)] == _outlinerFilter); };
        var searchRow = Row(_outlinerSearch, _outlinerFilterMenu); searchRow.AddThemeConstantOverride("separation", 4);
        section.AddChild(searchRow);

        _outliner = new SceneOutlinerTree
        {
            App = this,
            CustomMinimumSize = new Vector2(0, 118),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HideRoot = true,
            AllowRmbSelect = true,
            SelectMode = Tree.SelectModeEnum.Multi,
            DropModeFlags = (int)(Tree.DropModeFlagsEnum.OnItem | Tree.DropModeFlagsEnum.Inbetween)
        };
        _outliner.AddThemeFontSizeOverride("font_size", 12);
        _outliner.AddThemeConstantOverride("v_separation", 3);
        _outliner.AddThemeConstantOverride("h_separation", 4);
        _outliner.AddThemeConstantOverride("item_margin", 13);
        _outliner.AddThemeConstantOverride("button_margin", 3);
        _outliner.AddThemeConstantOverride("draw_guides", 0);
        foreach (string state in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" }) _outliner.AddThemeStyleboxOverride(state, CompactStyle(new Color("4a3d6b"), 0, 0));
        foreach (string state in new[] { "cursor", "cursor_unfocused" }) _outliner.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        _outliner.AddThemeStyleboxOverride("hovered", CompactStyle(new Color("292930"), 0, 0));
        foreach (string color in new[] { "font_selected_color", "font_hovered_selected_color" }) _outliner.AddThemeColorOverride(color, new Color("ffffff"));
        var outlinerFocus = CompactStyle(new Color(0, 0, 0, 0), 0, 0);
        outlinerFocus.BorderColor = new Color("695b8f");
        outlinerFocus.SetBorderWidthAll(1);
        _outliner.AddThemeStyleboxOverride("focus", outlinerFocus);
        _outliner.MultiSelected += HandleOutlinerMultiSelected;
        _outliner.ItemActivated += HandleOutlinerActivated;
        _outliner.ItemEdited += HandleOutlinerRenamed;
        _outliner.ButtonClicked += HandleOutlinerButtonClicked;
        _outliner.ItemMouseSelected += HandleOutlinerMouseSelected;
        _outliner.EmptyClicked += HandleOutlinerEmptyClicked;
        _outliner.MouseExited += () => HoverOutlinerRow("");
        _outliner.ItemCollapsed += item =>
        {
            string key = item.GetMetadata(0).AsString();
            if (_refreshingOutliner || string.IsNullOrEmpty(key)) return;
            if (item.Collapsed) _outlinerCollapsedIds.Add(key); else _outlinerCollapsedIds.Remove(key);
        };
        section.AddChild(_outliner);

        _outlinerContextMenu = new PopupMenu();
        _outlinerContextMenu.IdPressed += HandleOutlinerContextMenuAction;
        AddChild(_outlinerContextMenu);
        return section;
    }

    Texture2D OutlinerTypeIcon(Entry entry)
    {
        if (IsSceneLightKind(entry.Data.Kind)) return UiIcon("light", new Color("f0cd67"));
        if (IsNullHelperKind(entry.Data.Kind)) return UiIcon("null", new Color("7ce0d8"));
        if (entry.Node is RiggedActor || entry.Data.ActorFamily == "human") return UiIcon("actor", new Color("b9a8f0"));
        if (!string.IsNullOrEmpty(entry.Data.ActorFamily) || entry.NativeTrack != null) return UiIcon("animal", new Color("82cfb7"));
        return UiIcon("prop", new Color("9bb0cf"));
    }

    MenuButton? _outlinerAddMenu, _outlinerFilterMenu;
    static readonly string[] OutlinerFilters = { "All", "", "Cameras", "Cameras in the cut", "Characters", "Set & props", "Lights", "", "Visible", "Hidden", "Locked", "Animated" };
    string _outlinerFilter = "All", _outlinerHoverKey = "", _outlinerRevealed = "", _outlinerRenamingKey = "";
    /// <summary>Rows marked in the tree. The scene itself knows one camera and the objects; the tree also marks more cameras and folders.</summary>
    readonly HashSet<string> _outlinerMarked = new(StringComparer.Ordinal);

    internal void SetOutlinerFilter(string filter)
    {
        _outlinerFilter = filter; if (_outlinerFilterMenu != null) _outlinerFilterMenu.Text = filter + " ⌄"; RefreshObjects();
    }
    static bool HasKeys(Entry entry) => entry.Data.Path.Enabled || entry.Data.MotionClips.Count > 0 || entry.Data.Attachments.Count > 0 || entry.Data.PoseCorrections.Bones.Count + entry.Data.PoseCorrections.Root.Count > 0
        || entry.Data.TransformAnimation.Position.Count + entry.Data.TransformAnimation.Rotation.Count + entry.Data.TransformAnimation.Scale.Count > 0 || entry.Data.PropertyAnimation.Channels.Values.Any(c => c.Keys.Count > 0);
    static bool HasKeys(CameraEntry camera) => camera.LensKeys.Count + camera.Animation.Position.Count + camera.Animation.Rotation.Count + camera.Animation.Scale.Count > 0
        || camera.Movement.Mode != "None" || camera.PropertyAnimation.Channels.Values.Any(c => c.Keys.Count > 0);

    void RefreshObjects()
    {
        if (_restoringEntries || _outliner == null) return;
        _refreshingOutliner = true;
        var bar = _outliner.GetChildren(true).OfType<VScrollBar>().FirstOrDefault(); double scroll = bar?.Value ?? 0;
        _outliner.Clear();
        _outlinerItems.Clear();

        string query = (_outlinerSearch?.Text ?? "").Trim();
        bool hasQuery = query.Length > 0, filtered = _outlinerFilter != "All", narrowed = hasQuery || filtered;
        bool Has(string text) => text.Contains(query, StringComparison.OrdinalIgnoreCase);
        var byId = new Dictionary<string, Entry>(_entries.Count, StringComparer.Ordinal);
        foreach (var e in _entries) byId[e.Data.Id] = e;

        var childrenByParent = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
        var roots = new List<Entry>();
        foreach (var e in _entries)
        {
            string? pid = e.Data.Parent?.TargetId;
            if (!string.IsNullOrEmpty(pid) && pid != e.Data.Id && byId.ContainsKey(pid) && !HasOutlinerCycle(e.Data.Id, byId))
            {
                if (!childrenByParent.TryGetValue(pid, out var list)) childrenByParent[pid] = list = new List<Entry>();
                list.Add(e);
            }
            else roots.Add(e);
        }
        var folderById = _folders.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var rootsIn = roots.ToLookup(e => e.Data.FolderId is { } id && folderById.ContainsKey(id) ? id : "sec:" + SectionOf(e), StringComparer.Ordinal);
        var camerasIn = _cameras.ToLookup(c => c.FolderId is { } id && folderById.ContainsKey(id) ? id : "sec:" + SceneFolders.Cameras, StringComparer.Ordinal);
        var foldersIn = _folders.ToLookup(f => f.ParentId != "" ? f.ParentId : "sec:" + f.Section, StringComparer.Ordinal);
        var shotNumbers = ShotNumbers();

        bool Listed(Entry e) => _outlinerFilter switch
        {
            "All" => true,
            "Characters" => SectionOf(e) == SceneFolders.Characters,
            "Set & props" => SectionOf(e) == SceneFolders.Props,
            "Lights" => SectionOf(e) == SceneFolders.Lights,
            "Visible" => e.Shown,
            "Hidden" => !e.Shown,
            "Locked" => IsEffectivelyLocked(e),
            "Animated" => HasKeys(e),
            _ => false
        };
        bool ListedCamera(CameraEntry c) => _outlinerFilter switch
        {
            "All" or "Cameras" or "Visible" => true,
            "Cameras in the cut" => shotNumbers.ContainsKey(c.Id),
            "Locked" => CameraLocked(c),
            "Animated" => HasKeys(c),
            _ => false
        };
        // A folder that is searched for by its name shows everything in it.
        bool EntryMatches(Entry e, bool named) => Listed(e) && (!hasQuery || named || Has(e.Data.Name) || Has(e.Data.Parent?.BoneName ?? "") || Has(e.Data.Kind));
        bool CameraMatches(CameraEntry c, bool named) => ListedCamera(c) && (!hasQuery || named || Has(c.Name) || "camera".Contains(query, StringComparison.OrdinalIgnoreCase));
        bool BranchMatches(Entry e, bool named, HashSet<string> visited)
            => visited.Add(e.Data.Id) && (EntryMatches(e, named) || childrenByParent.TryGetValue(e.Data.Id, out var kids) && kids.Any(k => BranchMatches(k, named, visited)));

        var rootItem = _outliner.CreateItem();
        var rendered = new HashSet<string>(StringComparer.Ordinal);

        TreeItem AddRow(TreeItem parentItem, string key, string text)
        {
            var item = _outliner.CreateItem(parentItem);
            item.SetText(0, text); item.SetMetadata(0, key); item.Collapsed = !narrowed && _outlinerCollapsedIds.Contains(key);
            _outlinerItems[key] = item; return item;
        }
        void AddEntryNode(TreeItem parentItem, Entry entry, string[] path, bool named)
        {
            if (!rendered.Add(entry.Data.Id)) return;
            if (narrowed && !BranchMatches(entry, named, new HashSet<string>(StringComparer.Ordinal))) return;

            string label = SceneFolders.ShortName(entry.Data.Name, path);
            if (!string.IsNullOrEmpty(entry.Data.Parent?.BoneName)) label += $"  [{entry.Data.Parent.BoneName}]";
            bool isSoloTarget = IsSoloActive && _isolatedIds.Contains(entry.Data.Id);
            if (isSoloTarget) label += "  [SOLO]";
            var item = AddRow(parentItem, "obj:" + entry.Data.Id, label);
            item.SetIcon(0, OutlinerTypeIcon(entry));
            item.SetTooltipText(0, OutlinerEntryTooltip(entry));
            if (!entry.Shown) item.SetCustomColor(0, new Color("747380"));
            else if (isSoloTarget) item.SetCustomColor(0, new Color("ffdf7a"));
            else if (IsEffectivelyLocked(entry)) item.SetCustomColor(0, new Color("b0a7ac"));
            DecorateOutlinerRow(item, "obj:" + entry.Data.Id);

            if (childrenByParent.TryGetValue(entry.Data.Id, out var kids))
                foreach (var child in kids) AddEntryNode(item, child, path, named);
        }
        void AddCameraNode(TreeItem parentItem, CameraEntry cam, string[] path, bool named)
        {
            if (!CameraMatches(cam, named)) return;
            string key = "cam:" + cam.Id; bool isActive = cam.Rig == _shot;
            var item = AddRow(parentItem, key, SceneFolders.ShortName(cam.Name, path));
            item.SetIcon(0, UiIcon("camera", isActive ? new Color("c3aeff") : new Color("8b87a0")));
            item.SetTooltipText(0, cam.Name + (shotNumbers.TryGetValue(cam.Id, out var used) ? "\nUsed in shot " + string.Join(", ", used) : "") + (isActive ? "\nActive shot camera" : "") + (CameraLocked(cam) ? "\nLocked" : "") + "\nDouble-click to look through it");
            if (isActive) item.SetCustomColor(0, new Color("e4dbff"));
            else if (CameraLocked(cam)) item.SetCustomColor(0, new Color("b0a7ac"));
            if (used != null) item.SetMeta("badge", string.Join(" · ", used.Take(4)) + (used.Count > 4 ? " …" : ""));
            DecorateOutlinerRow(item, key);
        }
        int CountIn(string place) => rootsIn[place].Sum(CountBranch) + camerasIn[place].Count() + foldersIn[place].Sum(f => CountIn(f.Id));
        int CountBranch(Entry entry) { int count = 0; var seen = new HashSet<string>(StringComparer.Ordinal); void Walk(Entry e) { if (!seen.Add(e.Data.Id)) return; count++; if (childrenByParent.TryGetValue(e.Data.Id, out var kids)) kids.ForEach(Walk); } Walk(entry); return count; }
        void AddContents(TreeItem parentItem, string place, string[] path, bool named)
        {
            foreach (var folder in foldersIn[place])
            {
                string key = "fold:" + folder.Id; bool found = named || hasQuery && Has(folder.Name);
                var item = AddRow(parentItem, key, folder.Name);
                item.SetIcon(0, UiIcon("folder", _hiddenFolders.Contains(folder.Id) ? new Color("6d6654") : new Color("d3b36b")));
                item.SetTooltipText(0, folder.Name + (folder.Hidden ? "\nHidden with everything in it" : "") + (folder.Locked ? "\nLocked with everything in it" : "") + "\nA folder keeps things in order. It does not move them.\nDrag things into it · Right-click for menu");
                if (_hiddenFolders.Contains(folder.Id)) item.SetCustomColor(0, new Color("747380")); else if (_lockedFolders.Contains(folder.Id)) item.SetCustomColor(0, new Color("b0a7ac"));
                item.SetMeta("count", CountIn(folder.Id).ToString());
                AddContents(item, folder.Id, path.Append(folder.Name).ToArray(), found);
                if (narrowed && item.GetChildCount() == 0) { _outlinerItems.Remove(key); item.Free(); continue; }
                DecorateOutlinerRow(item, key);
            }
            foreach (var cam in camerasIn[place]) AddCameraNode(parentItem, cam, path, named);
            foreach (var entry in rootsIn[place]) AddEntryNode(parentItem, entry, path, named);
        }

        foreach (var (id, label) in SceneFolders.Sections)
        {
            string key = "sec:" + id; int count = CountIn(key);
            if (count == 0 && !foldersIn[key].Any()) continue;
            var header = AddRow(rootItem, key, label);
            header.SetSelectable(0, false); header.SetCustomBgColor(0, new Color("25252d")); header.SetCustomColor(0, new Color("d8d4e4"));
            header.SetMeta("count", count.ToString());
            AddContents(header, key, Array.Empty<string>(), false);
            if (narrowed && header.GetChildCount() == 0) { _outlinerItems.Remove(key); header.Free(); continue; }
            DecorateOutlinerRow(header, key);
        }
        // Render any leftover entries (e.g. if a loaded file had a malformed cycle)
        foreach (var e in _entries) if (!rendered.Contains(e.Data.Id)) AddEntryNode(rootItem, e, Array.Empty<string>(), false);

        if (_outlinerHeaderLabel != null)
        {
            int lockedCount = _entries.Count(e => e.Data.Locked) + _cameras.Count(c => c.Locked);
            _outlinerHeaderLabel.Text = "SCENE" + (IsSoloActive ? " · SOLO" : "");
            _outlinerHeaderLabel.TooltipText = $"{_entries.Count} objects, {_cameras.Count} cameras" + (lockedCount > 0 ? $", {lockedCount} locked" : ""); _outlinerHeaderLabel.MouseFilter = MouseFilterEnum.Pass;
        }

        if (bar != null) bar.Value = scroll;
        SyncOutlinerSelection(force: true);
        _refreshingOutliner = false;
    }

    /// <summary>An opened project starts at the top of the tree, with its folders as they were saved.</summary>
    void ShowTreeFromTop()
    {
        foreach (var folder in _folders) if (_outlinerItems.TryGetValue("fold:" + folder.Id, out var item)) item.Collapsed = folder.Collapsed;
        if (_outliner.GetRoot()?.GetFirstChild() is { } first) _outliner.ScrollToItem(first);
    }

    /// <summary>For each camera of the cut the numbers of its shots.</summary>
    Dictionary<string, List<int>> ShotNumbers()
    {
        var numbers = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < _shots.Count; i++) { if (!numbers.TryGetValue(_shots[i].CameraId, out var list)) numbers[_shots[i].CameraId] = list = new(); list.Add(i + 1); }
        return numbers;
    }
    string _outlinerCut = "";
    /// <summary>The tree says which shots a camera is in, so it follows the cut.</summary>
    void RefreshOutlinerShots()
    {
        string cut = string.Join(" ", _shots.Select(s => s.CameraId)); if (cut == _outlinerCut) return;
        _outlinerCut = cut; RefreshObjects();
    }

    const int EyeButton = 0, LockButton = 1, NoteButton = 9;
    /// <summary>The right end of a row: how many things are in it or the shots of a camera, and the eye and the lock while the mouse is there or when they are off.</summary>
    void DecorateOutlinerRow(TreeItem item, string key)
    {
        item.ClearButtons(); bool hover = key == _outlinerHoverKey;
        string note = item.HasMeta("badge") ? item.GetMeta("badge").AsString() : item.HasMeta("count") ? item.GetMeta("count").AsString() : "";
        if (note != "")
        {
            int width = (int)MathF.Ceiling(_outliner.GetThemeFont("font").GetStringSize(note, fontSize: 10).X) + (item.HasMeta("badge") ? 12 : 4);
            item.AddButton(0, BlankIcon(width), NoteButton, true);
        }
        bool eyes = true, hidden, shown, locked, byParent; string eyeTip, lockTip;
        if (key.StartsWith("fold:", StringComparison.Ordinal) && FolderById(key[5..]) is { } folder)
        {
            hidden = folder.Hidden; shown = !_hiddenFolders.Contains(folder.Id); locked = folder.Locked; byParent = _lockedFolders.Contains(folder.Id);
            eyeTip = hidden ? "Show the folder" : "Hide everything in the folder"; lockTip = locked ? "Unlock the folder" : "Lock everything in the folder"; eyes = hidden || FolderEntries(folder.Id).Count > 0;
        }
        else if (key.StartsWith("obj:", StringComparison.Ordinal) && _entries.FirstOrDefault(e => e.Data.Id == key[4..]) is { } entry)
        {
            hidden = !OwnVisible(entry); shown = entry.Shown; locked = entry.Data.Locked; byParent = IsEffectivelyLocked(entry);
            eyeTip = shown && !hidden ? "Hide object (H)" : (hidden ? "Show object (H)\n" : "") + VisibilitySource(entry);
            lockTip = locked ? "Unlock object" : byParent ? "Locked by its parent or folder" : "Lock object against accidental drag";
        }
        else if (key.StartsWith("cam:", StringComparison.Ordinal) && _cameras.FirstOrDefault(c => c.Id == key[4..]) is { } camera)
        {
            eyes = false; hidden = false; shown = true; locked = camera.Locked; byParent = CameraLocked(camera); eyeTip = "";
            lockTip = locked ? "Unlock camera" : byParent ? "Locked by its folder" : "Lock camera against accidental drag";
        }
        else return;
        // Both or none, so the icons stay where they are when the mouse comes.
        if (!hover && !hidden && !locked) return;
        if (eyes) item.AddButton(0, hidden ? UiIcon("eye_off", new Color("e0965c")) : !hover ? BlankIcon(14) : shown ? UiIcon("eye_on", new Color("b9b6c7")) : UiIcon("eye_off", new Color("6e6d7a")), EyeButton, false, eyeTip);
        item.AddButton(0, locked ? UiIcon("lock_closed", new Color("ef817d")) : !hover ? BlankIcon(14) : byParent ? UiIcon("lock_closed", new Color("8a6a6c")) : UiIcon("lock_open", new Color("8c8b99")), LockButton, false, lockTip);
    }
    Texture2D BlankIcon(int width)
    {
        string key = "blank:" + width; if (_uiIconCache.TryGetValue(key, out var cached)) return cached;
        return _uiIconCache[key] = ImageTexture.CreateFromImage(Image.CreateEmpty(width, 14, false, Image.Format.Rgba8));
    }
    void HoverOutlinerRow(string key)
    {
        if (key == _outlinerHoverKey) return;
        string before = _outlinerHoverKey; _outlinerHoverKey = key;
        if (_outlinerItems.TryGetValue(before, out var left)) DecorateOutlinerRow(left, before);
        if (_outlinerItems.TryGetValue(key, out var entered)) DecorateOutlinerRow(entered, key);
    }
    void FoldWholeTree(bool collapsed)
    {
        foreach (var (key, item) in _outlinerItems.ToArray()) if (item.GetChildCount() > 0 && !(collapsed && key.StartsWith("sec:", StringComparison.Ordinal))) item.Collapsed = collapsed;
    }

    static bool HasOutlinerCycle(string startId, Dictionary<string, Entry> byId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { startId };
        string? cur = byId[startId].Data.Parent?.TargetId;
        while (!string.IsNullOrEmpty(cur) && byId.TryGetValue(cur, out var next))
        {
            if (!seen.Add(cur)) return true;
            cur = next.Data.Parent?.TargetId;
        }
        return false;
    }

    string OutlinerEntryTooltip(Entry entry)
    {
        var parts = new List<string> { entry.Data.Name };
        if (!string.IsNullOrEmpty(entry.Data.Parent?.TargetId))
        {
            var parent = _entries.FirstOrDefault(e => e.Data.Id == entry.Data.Parent.TargetId);
            if (parent != null)
                parts.Add("Attached to " + parent.Data.Name + (string.IsNullOrEmpty(entry.Data.Parent.BoneName) ? "" : $" ({entry.Data.Parent.BoneName})"));
        }
        if (!entry.Shown || _stateChanges.Count > 0) parts.Add(VisibilitySource(entry));
        if (entry.Data.Locked) parts.Add("Locked");
        parts.Add("Drag onto another object to attach, into a folder to sort · Double-click to frame · Right-click for menu");
        return string.Join("\n", parts);
    }

    string PrimaryOutlinerKey => _selected != null ? "obj:" + _selected.Data.Id : _selectedCamera != null ? "cam:" + _selectedCamera.Id : _selectedFolderId != "" ? "fold:" + _selectedFolderId : "";
    void KeepMarked(IEnumerable<string> keys) { _outlinerMarked.Clear(); foreach (string key in keys) _outlinerMarked.Add(key); }

    void SyncOutlinerSelection(bool force = false)
    {
        if (_selected != null || _selectedCamera != null) _selectedFolderId = "";
        if (_outliner == null || (_syncingFromOutliner && !force)) return;
        bool was = _refreshingOutliner;
        _refreshingOutliner = true;
        _outliner.DeselectAll();
        string primary = PrimaryOutlinerKey;
        if (!_outlinerMarked.Contains(primary)) _outlinerMarked.Clear();
        foreach (string key in _outlinerMarked)
            if (!key.StartsWith("obj:", StringComparison.Ordinal) && _outlinerItems.TryGetValue(key, out var marked)) marked.Select(0);
        foreach (string extraId in _multiSelectedIds)
            if (_outlinerItems.TryGetValue("obj:" + extraId, out var extraItem)) extraItem.Select(0);
        if (_outlinerItems.TryGetValue(primary, out var item))
        {
            item.Select(0);
            // What was picked in the picture is looked up in the tree once. After that a folder the user closes stays closed.
            if (primary != _outlinerRevealed)
            {
                _refreshingOutliner = was;
                for (var above = item.GetParent(); above != null; above = above.GetParent()) if (above.Collapsed) { above.Collapsed = false; _outlinerCollapsedIds.Remove(above.GetMetadata(0).AsString()); }
                _refreshingOutliner = true; _outliner.ScrollToItem(item);
            }
        }
        _outlinerRevealed = primary;
        _refreshingOutliner = was;
    }

    void HandleOutlinerMultiSelected(TreeItem item, long column, bool selected)
    {
        if (_refreshingOutliner || _outliner == null) return;
        if (selected) _outlinerLastClickedKey = item.GetMetadata(0).AsString();
        if (_outlinerSyncQueued) return;
        _outlinerSyncQueued = true;
        Callable.From(ApplyDeferredOutlinerSelection).CallDeferred();
    }

    void ApplyDeferredOutlinerSelection()
    {
        _outlinerSyncQueued = false;
        if (_refreshingOutliner || _outliner == null || !GodotObject.IsInstanceValid(_outliner)) return;
        var rows = new List<string>();
        for (var cur = _outliner.GetNextSelected(null); cur != null; cur = _outliner.GetNextSelected(cur)) rows.Add(cur.GetMetadata(0).AsString());
        if (rows.Count == 0) return;
        ApplyOutlinerRows(rows, _outlinerLastClickedKey);
    }
    /// <summary>Selects what the marked rows stand for. The last clicked one is shown in Properties.</summary>
    void ApplyOutlinerRows(IReadOnlyList<string> rows, string clicked)
    {
        KeepMarked(rows);
        string Pick(string kind) => clicked.StartsWith(kind, StringComparison.Ordinal) && rows.Contains(clicked) ? clicked : "";
        var objects = rows.Where(r => r.StartsWith("obj:", StringComparison.Ordinal)).Select(r => r[4..]).ToList();
        string folder = Pick("fold:"), camera = Pick("cam:");
        if (folder == "" && camera == "" && objects.Count == 0) { camera = rows.LastOrDefault(r => r.StartsWith("cam:", StringComparison.Ordinal)) ?? ""; if (camera == "") folder = rows[^1]; }
        _syncingFromOutliner = true;
        try
        {
            _timeline.ClearKeySelection();
            _multiSelectedIds.Clear();
            if (folder != "") { Select(null); _selectedFolderId = folder[5..]; }
            else if (camera != "") { if (_cameras.FirstOrDefault(c => c.Id == camera[4..]) is { } cam) SelectCamera(cam); }
            if (folder != "" || camera != "") { _outlinerRevealed = PrimaryOutlinerKey; return; }
            foreach (var id in objects) _multiSelectedIds.Add(id);
            string primaryId = Pick("obj:") is { Length: > 0 } own ? own[4..] : objects[^1];
            if (_entries.FirstOrDefault(e => e.Data.Id == primaryId) is { } primary) Select(primary, keepMultiSelection: true);
            _outlinerRevealed = PrimaryOutlinerKey;
        }
        finally { _syncingFromOutliner = false; }
    }

    void SelectByOutlinerKey(string key, bool additive)
    {
        if (key.StartsWith("obj:", StringComparison.Ordinal))
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == key[4..]);
            if (entry != null) Select(entry, keepMultiSelection: additive);
        }
        else if (key.StartsWith("cam:", StringComparison.Ordinal))
        {
            var cam = _cameras.FirstOrDefault(c => c.Id == key[4..]);
            if (cam != null) SelectCamera(cam);
        }
        else if (key.StartsWith("fold:", StringComparison.Ordinal)) SelectFolder(key[5..]);
    }

    void HandleOutlinerActivated()
    {
        if (_outliner == null) return;
        var item = _outliner.GetSelected();
        if (item == null) return;
        string key = item.GetMetadata(0).AsString();
        if (key.StartsWith("fold:", StringComparison.Ordinal)) { item.Collapsed = !item.Collapsed; return; }
        SelectByOutlinerKey(key, additive: false);
        if (key.StartsWith("cam:", StringComparison.Ordinal))
        {
            if (!_pilot) TogglePilot();
        }
        else FrameSelected();
    }

    void HandleOutlinerButtonClicked(TreeItem item, long column, long id, long mouseButtonIndex)
    {
        if (mouseButtonIndex != (long)MouseButton.Left || IsBusy) return;
        string key = item.GetMetadata(0).AsString();
        // The tree is built again by what follows, so the clicked row has to be left first.
        Callable.From(() =>
        {
            if (key.StartsWith("fold:", StringComparison.Ordinal) && FolderById(key[5..]) is { } folder)
            {
                if (id == EyeButton) ToggleFolderHidden(folder); else if (id == LockButton) ToggleFolderLocked(folder);
            }
            else if (key.StartsWith("obj:", StringComparison.Ordinal) && _entries.FirstOrDefault(e => e.Data.Id == key[4..]) is { } entry)
            {
                if (id == EyeButton) ToggleObjectVisibility(entry); else if (id == LockButton) ToggleObjectLocked(entry);
            }
            else if (id == LockButton && _cameras.FirstOrDefault(c => "cam:" + c.Id == key) is { } cam) ToggleCameraLocked(cam);
        }).CallDeferred();
    }

    void HandleOutlinerMouseSelected(Vector2 position, long mouseButtonIndex)
    {
        if (mouseButtonIndex != (long)MouseButton.Right || _outliner == null || _outlinerContextMenu == null) return;
        var item = _outliner.GetItemAtPosition(position);
        if (item == null) return;
        _outlinerContextKey = item.GetMetadata(0).AsString();
        // A right click on a row that is already selected is meant for the whole selection.
        if (!(_outlinerMarked.Contains(_outlinerContextKey) && _outlinerMarked.Contains(PrimaryOutlinerKey)) && !(_outlinerContextKey.StartsWith("obj:", StringComparison.Ordinal) && HasMultiObjectSelection && _multiSelectedIds.Contains(_outlinerContextKey[4..])))
            SelectByOutlinerKey(_outlinerContextKey, additive: false);
        ShowOutlinerContextMenu(_outliner.GetScreenPosition() + position);
    }

    void HandleOutlinerEmptyClicked(Vector2 position, long mouseButtonIndex)
    {
        if (mouseButtonIndex == (long)MouseButton.Left) { _multiSelectedIds.Clear(); _selectedFolderId = ""; Select(null); return; }
        if (mouseButtonIndex != (long)MouseButton.Right || _outlinerContextMenu == null) return;
        _outlinerContextKey = "";
        _outlinerContextMenu.Clear(true);
        _outlinerContextMenu.AddItem("New folder (Ctrl+Shift+G)", 20);
        _outlinerContextMenu.AddItem("Sort into folders by name", 23);
        _outlinerContextMenu.AddSeparator();
        _outlinerContextMenu.AddItem("Add Null / Pivot", 106);
        _outlinerContextMenu.AddItem("Add Point light", 100);
        _outlinerContextMenu.AddItem("Add Directional light", 101);
        _outlinerContextMenu.AddItem("Add Camera from view", 102);
        _outlinerContextMenu.AddSeparator();
        _outlinerContextMenu.AddItem("Lock environment / static props", 103);
        _outlinerContextMenu.AddItem("Unlock all scene items", 104);
        _outlinerContextMenu.AddItem("Show all hidden objects (Alt+H)", 105);
        if (IsSoloActive) _outlinerContextMenu.AddItem("Exit Solo / Isolate (Shift+H)", 107);
        _outlinerContextMenu.Position = (Vector2I)(_outliner.GetScreenPosition() + position);
        _outlinerContextMenu.Popup();
    }
    internal void ShowSectionMenu(string key, Vector2 screenPos)
    {
        if (_outlinerContextMenu == null) return;
        _outlinerContextKey = key; _outlinerContextMenu.Clear(true);
        _outlinerContextMenu.AddItem("New folder", 24);
        _outlinerContextMenu.AddItem("Sort into folders by name", 23);
        _outlinerContextMenu.Position = (Vector2I)screenPos; _outlinerContextMenu.Popup();
    }

    /// <summary>The places something can be moved to: sections, then every folder with what it is in.</summary>
    PopupMenu MoveToMenu(IReadOnlyList<string> keys)
    {
        var menu = new PopupMenu(); var places = new List<(string Folder, string Section)>();
        menu.AddItem("New folder…", 0); menu.AddSeparator();
        void Place(string label, string folder, string section) { places.Add((folder, section)); menu.AddItem(label, places.Count); }
        if (keys.All(k => k.StartsWith("fold:", StringComparison.Ordinal))) foreach (var (id, label) in SceneFolders.Sections) Place(label, "", id);
        else Place("No folder", "", PlaceOfKey(keys[0]).Section);
        var free = _folders.Where(f => !keys.Any(k => k.StartsWith("fold:", StringComparison.Ordinal) && SceneFolders.Inside(_folders, f.Id, k[5..]))).ToList();
        if (free.Count > 0) menu.AddSeparator();
        foreach (var folder in free) Place(string.Join(" / ", FolderChain(folder).Reverse().Select(f => f.Name)), folder.Id, folder.Section);
        menu.IdPressed += id =>
        {
            if (id == 0) { if (OperationRunning()) return; var (parent, section) = PlaceOfKey(keys[0]); RenameInTree("fold:" + CreateFolder("", parent, section, keys).Id); }
            else MoveToFolder(keys, places[(int)id - 1].Folder, places[(int)id - 1].Section);
        };
        return menu;
    }

    void ShowOutlinerContextMenu(Vector2 screenPos)
    {
        if (_outlinerContextMenu == null) return;
        _outlinerContextMenu.Clear(true);
        bool isObj = _outlinerContextKey.StartsWith("obj:", StringComparison.Ordinal);
        Entry? entry = isObj ? _entries.FirstOrDefault(e => e.Data.Id == _outlinerContextKey[4..]) : null;
        CameraEntry? cam = !isObj && _outlinerContextKey.StartsWith("cam:", StringComparison.Ordinal)
            ? _cameras.FirstOrDefault(c => c.Id == _outlinerContextKey[4..]) : null;
        var folder = _outlinerContextKey.StartsWith("fold:", StringComparison.Ordinal) ? FolderById(_outlinerContextKey[5..]) : null;
        if (entry == null && cam == null && folder == null) return;

        bool multi = entry != null && HasMultiObjectSelection && _multiSelectedIds.Contains(entry.Data.Id);
        int multiCount = multi ? SelectedEntries().Count : 1;
        string groupSuffix = multi ? $" ({multiCount})" : "";
        var targets = OutlinerTargets();
        void AddMoveTo()
        {
            _outlinerContextMenu.AddSubmenuNodeItem("Move to folder" + (targets.Count > 1 ? $" ({targets.Count})" : ""), MoveToMenu(targets), 21);
        }

        if (folder != null)
        {
            _outlinerContextMenu.AddItem("Select contents", 22);
            _outlinerContextMenu.AddItem("Frame contents (F)", 1);
            _outlinerContextMenu.AddItem("Rename (F2)", 2);
            _outlinerContextMenu.AddItem("New folder inside", 20);
            _outlinerContextMenu.AddSeparator();
            _outlinerContextMenu.AddItem(folder.Hidden ? "Show" : "Hide", 4);
            _outlinerContextMenu.AddItem("Solo / Isolate contents", 11);
            _outlinerContextMenu.AddItem(folder.Locked ? "Unlock" : "Lock", 5);
            AddMoveTo();
            _outlinerContextMenu.AddSeparator();
            _outlinerContextMenu.AddItem("Remove folder, keep contents (Del)", 8);
        }
        else
        {
            _outlinerContextMenu.AddItem("Frame (F)", 1);
            if (cam != null) _outlinerContextMenu.AddItem(_pilot && cam.Rig == _shot ? "Exit camera view (Numpad 0)" : "Enter camera view (Numpad 0)", 9);
            if (!multi) _outlinerContextMenu.AddItem("Rename (F2)", 2);
            _outlinerContextMenu.AddItem("Duplicate" + groupSuffix + " (Ctrl+D)", 3);
            AddMoveTo();
            _outlinerContextMenu.AddSeparator();
        }
        if (entry != null)
        {
            _outlinerContextMenu.AddItem((OwnVisible(entry) ? "Hide" : "Show") + groupSuffix + " (H)", 4);
            _outlinerContextMenu.AddItem(IsSoloActive && _isolatedIds.Contains(entry.Data.Id) ? "Exit Solo / Isolate (Shift+H)" : "Solo / Isolate" + groupSuffix + " (Shift+H)", 11);
            _outlinerContextMenu.AddItem((entry.Data.Locked ? "Unlock" : "Lock") + groupSuffix, 5);
            _outlinerContextMenu.AddItem("Place on ground", 6);
            _outlinerContextMenu.AddItem("Group under Null" + groupSuffix + " (Ctrl+G)", 10);
            if ((multi && SelectedEntries().Any(e => e.Data.Parent != null && !string.IsNullOrEmpty(e.Data.Parent.TargetId)))
                || (entry.Data.Parent != null && !string.IsNullOrEmpty(entry.Data.Parent.TargetId)))
                _outlinerContextMenu.AddItem("Detach to World" + groupSuffix, 7);
            if (_selected == entry) AddStateMenuItems(_outlinerContextMenu);
        }
        else if (cam != null)
        {
            _outlinerContextMenu.AddItem(cam.Locked ? "Unlock" : "Lock", 5);
        }
        if (folder == null)
        {
            _outlinerContextMenu.AddSeparator();
            _outlinerContextMenu.AddItem("Delete" + groupSuffix + " (Del)", 8);
        }

        _outlinerContextMenu.Position = (Vector2I)screenPos;
        _outlinerContextMenu.Popup();
    }

    void HandleOutlinerContextMenuAction(long id)
    {
        if(OperationRunning()||HandleStateMenu(id))return;
        switch (id)
        {
            case 20: NewFolderFromSelection(); return;
            case 23: SortIntoFoldersByName(_outlinerContextKey.StartsWith("sec:", StringComparison.Ordinal) ? _outlinerContextKey[4..] : null); return;
            case 24: RenameInTree("fold:" + CreateFolder("", "", _outlinerContextKey[4..], Array.Empty<string>()).Id); return;
        }
        if (_outlinerContextKey.StartsWith("fold:", StringComparison.Ordinal) && FolderById(_outlinerContextKey[5..]) is { } folder)
        {
            switch (id)
            {
                case 1: FrameFolder(folder.Id); return;
                case 2: RenameInTree(_outlinerContextKey); return;
                case 4: ToggleFolderHidden(folder); return;
                case 5: ToggleFolderLocked(folder); return;
                case 8: DeleteFolder(folder); return;
                case 11: SoloFolder(folder.Id); return;
                case 22: SelectFolderContents(folder.Id); return;
            }
        }
        switch (id)
        {
            case 1: FrameSelected(); break;
            case 2: OpenRenameSelectedDialog(); break;
            case 3: DuplicateSelected(); break;
            case 4: if (_selected != null) ToggleObjectVisibility(_selected); break;
            case 5:
                if (_selected != null) ToggleObjectLocked(_selected);
                else if (_selectedCamera != null) ToggleCameraLocked(_selectedCamera);
                break;
            case 6: PlaceSelectedOnGround(); break;
            case 7:
                if (HasMultiObjectSelection)
                {
                    var attached = SelectedEntries().Where(e => e.Data.Parent != null && !string.IsNullOrEmpty(e.Data.Parent.TargetId)).ToList();
                    if (attached.Count > 0)
                    {
                        PushUndo();
                        foreach (var e in attached) DetachObjectParent(e, keepWorldPose: true, pushUndo: false);
                        Status($"Detached {attached.Count} objects to world space.");
                    }
                }
                else if (_selected != null) DetachObjectParent(_selected, keepWorldPose: true);
                break;
            case 8: DeleteOutlinerSelection(); break;
            case 9: TogglePilot(); break;
            case 10: GroupSelectedUnderNull(); break;
            case 11: ToggleIsolateSelected(); break;
            case 100: AddSceneLight("point_light"); break;
            case 101: AddSceneLight("directional_light"); break;
            case 102: AddCameraFromView(false); break;
            case 103: LockEnvironmentObjects(); break;
            case 104: UnlockAllSceneItems(); break;
            case 105: ShowAllHiddenObjects(); break;
            case 106: AddNullHelper(); break;
            case 107: ExitIsolateMode(); break;
        }
    }

    void ToggleObjectVisibility(Entry entry)
    {
        var targets = HasMultiObjectSelection && _multiSelectedIds.Contains(entry.Data.Id)
            ? SelectedEntries()
            : new List<Entry> { entry };
        bool nextVisible = !OwnVisible(entry);
        PushUndo();
        foreach (var t in targets) SetOwnVisible(t, nextVisible);
        ApplyEffectiveVisibilityToAllEntries();
        RefreshAllObjectLabels();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(targets.Count > 1
            ? $"{targets.Count} objects {(nextVisible ? "shown." : "hidden.")}"
            : entry.Data.Name + (nextVisible ? " shown." : " hidden."));
    }

    void ToggleObjectLocked(Entry entry)
    {
        var targets = HasMultiObjectSelection && _multiSelectedIds.Contains(entry.Data.Id)
            ? SelectedEntries()
            : new List<Entry> { entry };
        bool nextLocked = !entry.Data.Locked;
        PushUndo();
        foreach (var t in targets) t.Data.Locked = nextLocked;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(targets.Count > 1
            ? $"{targets.Count} objects {(nextLocked ? "locked." : "unlocked.")}"
            : entry.Data.Name + (nextLocked ? " locked (protected from viewport drags)." : " unlocked."));
    }

    void ToggleCameraLocked(CameraEntry camera)
    {
        var targets = _outlinerMarked.Contains("cam:" + camera.Id) ? _cameras.Where(c => _outlinerMarked.Contains("cam:" + c.Id)).ToList() : new List<CameraEntry> { camera };
        bool locked = !camera.Locked;
        PushUndo();
        foreach (var target in targets) target.Locked = locked;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status((targets.Count > 1 ? $"{targets.Count} cameras" : camera.Name) + (camera.Locked ? " locked." : " unlocked."));
    }

    bool IsLikelyEnvironmentProp(Entry entry)
    {
        if (entry.Node is RiggedActor || entry.NativeTrack != null || IsEditorHelperKind(entry.Data.Kind)) return false;
        if (entry.Data.Path.Enabled || entry.Data.MotionClips.Count > 0) return false;
        if (entry.Data.TransformAnimation.Position.Count + entry.Data.TransformAnimation.Rotation.Count + entry.Data.TransformAnimation.Scale.Count > 0) return false;
        if (entry.Data.PropertyAnimation.Channels.Values.Any(c => c.Keys.Count > 0)) return false;
        if (!string.IsNullOrEmpty(entry.Data.LibraryModelId) && ContentCatalog.Find(entry.Data.LibraryModelId) is { } model)
            if (model.Category is "Architecture" or "Nature") return true;
        string lower = (entry.Data.Name + " " + entry.Data.Kind).ToLowerInvariant();
        return lower.Contains("road") || lower.Contains("street") || lower.Contains("asphalt") || lower.Contains("sidewalk")
            || lower.Contains("wall") || lower.Contains("building") || lower.Contains("floor") || lower.Contains("ground")
            || lower.Contains("tree") || lower.Contains("curb") || lower.Contains("lamp") || lower.Contains("fence")
            || lower.Contains("facade") || lower.Contains("boulevard") || lower.Contains("stripe") || lower.Contains("bench");
    }

    void LockEnvironmentObjects()
    {
        var targets = _entries.Where(e => !e.Data.Locked && IsLikelyEnvironmentProp(e)).ToList();
        if (targets.Count == 0) targets = _entries.Where(e => !e.Data.Locked && e.Node is not RiggedActor && e.NativeTrack == null && !IsEditorHelperKind(e.Data.Kind) && !e.Data.Path.Enabled && e.Data.PropertyAnimation.Channels.Count == 0).ToList();
        if (targets.Count == 0) { Status("No unlocked static environment props to lock."); return; }
        PushUndo();
        foreach (var e in targets) e.Data.Locked = true;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"Locked {targets.Count} static environment/prop item{(targets.Count == 1 ? "" : "s")}.");
    }

    void UnlockAllSceneItems()
    {
        int count = _entries.Count(e => e.Data.Locked) + _cameras.Count(c => c.Locked) + _folders.Count(f => f.Locked);
        if (count == 0) { Status("All scene items are already unlocked."); return; }
        PushUndo();
        foreach (var e in _entries) e.Data.Locked = false;
        foreach (var c in _cameras) c.Locked = false;
        foreach (var f in _folders) f.Locked = false;
        FoldersChanged();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"Unlocked {count} scene item{(count == 1 ? "" : "s")}.");
    }

    void ShowAllHiddenObjects()
    {
        var hidden = _entries.Where(e => !e.Data.Visible).ToList();
        bool wasSolo = IsSoloActive;
        var folders = _folders.Where(f => f.Hidden).ToList();
        if (hidden.Count + folders.Count == 0 && !wasSolo) { Status("All scene objects are already visible."); return; }
        PushUndo();
        _isolatedIds.Clear();
        foreach (var e in hidden) e.Data.Visible = true;
        foreach (var f in folders) f.Hidden = false;
        FoldersChanged();
        ApplyEffectiveVisibilityToAllEntries();
        RefreshAllObjectLabels();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(wasSolo && hidden.Count + folders.Count == 0
            ? "Exited Solo mode — all objects visible."
            : $"Shown {hidden.Count} hidden object{(hidden.Count == 1 ? "" : "s")}" + (folders.Count > 0 ? $" and {folders.Count} folder{(folders.Count == 1 ? "" : "s")}" : "") + (wasSolo ? " and exited Solo mode." : "."));
    }

    void ReorderEntriesRelativeTo(IReadOnlyList<Entry> moved, Entry anchor, bool insertAfter)
    {
        if (moved.Count == 0 || moved.Contains(anchor)) return;
        var movedSet = moved.Select(e => e.Data.Id).ToHashSet(StringComparer.Ordinal);
        var orderedMoved = _entries.Where(e => movedSet.Contains(e.Data.Id)).ToList();
        _entries.RemoveAll(e => movedSet.Contains(e.Data.Id));
        int idx = _entries.IndexOf(anchor);
        if (idx < 0) _entries.AddRange(orderedMoved);
        else _entries.InsertRange(insertAfter ? idx + 1 : idx, orderedMoved);
    }

    /// <summary>Renames a row right in the tree. Without the tree in view a small window asks.</summary>
    internal void RenameInTree(string key)
    {
        if (_outliner == null || !_outliner.IsVisibleInTree() || !_outlinerItems.TryGetValue(key, out var item)) { OpenRenameDialog(key); return; }
        _outlinerRenamingKey = key;
        for (var above = item.GetParent(); above != null; above = above.GetParent()) above.Collapsed = false;
        item.SetText(0, KeyName(key)); item.SetEditable(0, true); _outliner.ScrollToItem(item); _outliner.GrabFocus();
        // The menu or the drag that asked for it closes first.
        Callable.From(() =>
        {
            if (_outlinerRenamingKey != key || !_outlinerItems.TryGetValue(key, out var row)) return;
            row.SetText(0, KeyName(key)); row.SetEditable(0, true); bool was = _refreshingOutliner; _refreshingOutliner = true; _outliner.SetSelected(row, 0); _refreshingOutliner = was;
            if (!_outliner.EditSelected(true)) EndRenameInTree();
        }).CallDeferred();
    }
    void HandleOutlinerRenamed()
    {
        var item = _outliner.GetEdited(); if (item == null) return;
        string key = item.GetMetadata(0).AsString(), name = item.GetText(0); _outlinerRenamingKey = "";
        Callable.From(() => { RenameByKey(key, name); RefreshObjects(); }).CallDeferred();
    }
    void EndRenameInTree() { if (_outlinerRenamingKey == "") return; _outlinerRenamingKey = ""; RefreshObjects(); }

    internal void RenameByKey(string key, string name)
    {
        name = name.Trim(); if (name == "" || name == KeyName(key)) return;
        PushUndo();
        if (key.StartsWith("obj:", StringComparison.Ordinal) && _entries.FirstOrDefault(e => e.Data.Id == key[4..]) is { } entry) { entry.Data.Name = name; if (entry == _selected) _name.Text = name; }
        else if (key.StartsWith("cam:", StringComparison.Ordinal) && _cameras.FirstOrDefault(c => c.Id == key[4..]) is { } camera) { camera.Name = name; if (camera == _selectedCamera) _name.Text = name; RefreshCameraChoices(); }
        else if (key.StartsWith("fold:", StringComparison.Ordinal) && FolderById(key[5..]) is { } folder) folder.Name = name;
        RefreshAllObjectLabels(); RefreshObjects(); RefreshTimelineSize(); RefreshProjectDirtyState();
        Status("Renamed to " + name + ".");
    }

    void OpenRenameSelectedDialog() { if (PrimaryOutlinerKey is { Length: > 0 } key) RenameInTree(key); }
    void OpenRenameDialog(string key)
    {
        string current = KeyName(key);
        if (string.IsNullOrEmpty(current)) return;
        var dialog = new ConfirmationDialog { Title = "Rename item", Exclusive = true, Transient = true, MinSize = new Vector2I(340, 120) };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        box.AddChild(Text("New name", 12));
        var input = new LineEdit { Text = current, SelectAllOnFocus = true, CustomMinimumSize = new Vector2(300, 30) };
        box.AddChild(input);
        dialog.AddChild(box);
        AddChild(dialog);
        bool handled = false;
        void Apply()
        {
            if (handled) return;
            handled = true;
            RenameByKey(key, input.Text);
            dialog.QueueFree();
        }
        input.TextSubmitted += _ => Apply();
        dialog.Confirmed += Apply;
        dialog.Canceled += () => { if (!handled) { handled = true; dialog.QueueFree(); } };
        dialog.PopupCentered(new Vector2I(360, 130));
        input.GrabFocus();
    }

    /// <summary>Delete in the tree: a folder goes and leaves its contents, marked cameras go together, objects as anywhere else.</summary>
    void DeleteOutlinerSelection()
    {
        if (_selectedFolderId != "" && FolderById(_selectedFolderId) is { } folder) { DeleteFolder(folder); return; }
        var cameras = _selectedCamera == null ? new() : _cameras.Where(c => _outlinerMarked.Contains("cam:" + c.Id)).ToList();
        if (cameras.Count < 2) { DeleteSelected(); return; }
        if (OperationRunning()) return;
        var going = cameras.Where(c => !CameraLocked(c)).ToList();
        if (going.Count == 0) { Status("The selected cameras are locked. Unlock them in SCENE to delete."); return; }
        if (going.Count == _cameras.Count) { Status("A scene must keep at least one camera."); return; }
        PushUndo();
        foreach (var camera in going) { _cameras.Remove(camera); _world.RemoveChild(camera.Rig); camera.Rig.QueueFree(); }
        PruneStates(); _outlinerMarked.Clear(); SelectCamera(_cameras[0]); RefreshObjects(); if (_category == "Cameras") ShowCategory("Cameras");
        Status($"{going.Count} cameras removed." + (going.Count < cameras.Count ? " Locked ones stay." : ""));
    }

    static bool IsKind(string key, string kind) => key.StartsWith(kind, StringComparison.Ordinal);
    static List<T> Reordered<T>(List<T> list, HashSet<T> moved, T anchor, bool after)
    {
        if (moved.Contains(anchor)) return list;
        var rest = list.Where(i => !moved.Contains(i)).ToList(); rest.InsertRange(rest.IndexOf(anchor) + (after ? 1 : 0), list.Where(moved.Contains)); return rest;
    }
    internal bool CanDropOnOutliner(IReadOnlyList<string> keys, string target, int section)
    {
        if (keys.Count == 0) return false;
        if (IsKind(target, "fold:")) return keys.Any(k => !IsKind(k, "fold:") || !SceneFolders.Inside(_folders, target[5..], k[5..]));
        if (!IsKind(target, "obj:") || !keys.All(k => IsKind(k, "obj:"))) return true;
        string? parent = section == 0 ? target[4..] : _entries.FirstOrDefault(e => e.Data.Id == target[4..])?.Data.Parent?.TargetId;
        return string.IsNullOrEmpty(parent) || keys.Any(k => k[4..] != parent && !ParentChoiceMakesCycle(k[4..], parent));
    }
    /// <summary>What dragging rows onto another row does. Section: 0 on the row, -1 above it, 1 below it.</summary>
    internal void DropOnOutliner(IReadOnlyList<string> dragged, string target, int section)
    {
        var keys = OutermostKeys(dragged); if (keys.Count == 0 || OperationRunning() || !CanDropOnOutliner(keys, target, section)) return;
        if (target == "" || !IsKind(target, "sec:") && !KeyExists(target))
        {
            PushUndo(); foreach (string key in keys) PlaceInFolder(new[] { key }, "", PlaceOfKey(key).Section); KeepMarked(keys); FoldersEdited($"Took {DescribeKeys(keys)} out of folders and parents."); return;
        }
        if (IsKind(target, "sec:")) { MoveToFolder(keys, "", target[4..]); return; }
        if (IsKind(target, "fold:"))
        {
            var folder = FolderById(target[5..])!;
            if (section == 0 || !keys.All(k => IsKind(k, "fold:"))) { MoveToFolder(keys, folder.Id, folder.Section); return; }
            PushUndo(); var moved = PlaceInFolder(keys, folder.ParentId, folder.Section).Select(k => FolderById(k[5..])!).ToHashSet();
            _folders = Reordered(_folders, moved, folder, section > 0); FoldersEdited($"Moved {DescribeKeys(keys)}."); return;
        }
        if (IsKind(target, "obj:") && keys.All(k => IsKind(k, "obj:")))
        {
            string targetId = target[4..]; var anchor = _entries.First(e => e.Data.Id == targetId);
            string? parent = section == 0 ? targetId : anchor.Data.Parent?.TargetId; if (!_entries.Any(e => e.Data.Id == parent)) parent = null;
            var moved = keys.Select(k => _entries.First(e => e.Data.Id == k[4..])).Where(e => e != anchor && (parent == null || e.Data.Id != parent && !ParentChoiceMakesCycle(e.Data.Id, parent))).ToList();
            if (moved.Count == 0) return;
            PushUndo();
            if (parent == null) PlaceInFolder(moved.Select(e => "obj:" + e.Data.Id), FolderOf(anchor)?.Id ?? "", SectionOf(anchor));
            else foreach (var e in moved) if (e.Data.Parent?.TargetId != parent) AttachObjectParent(e, parent, "", keepWorldPose: true, pushUndo: false);
            if (section != 0) ReorderEntriesRelativeTo(moved, anchor, insertAfter: section > 0);
            FoldersChanged(); ApplyEffectiveVisibilityToAllEntries(); RefreshAllObjectLabels(); RefreshObjects(); RefreshTimelineSize(); RefreshProjectDirtyState();
            SelectEntries(moved, section == 0 ? $"Attached {(moved.Count == 1 ? moved[0].Data.Name : moved.Count + " objects")} to {anchor.Data.Name}." : moved.Count > 1 ? $"Moved {moved.Count} objects." : $"Moved {moved[0].Data.Name}.");
            return;
        }
        // Next to something of another kind: into the same folder.
        var (place, listed) = PlaceOfKey(target); PushUndo(); var placed = PlaceInFolder(keys, place, listed); KeepMarked(placed);
        if (IsKind(target, "cam:"))
        {
            var order = Reordered(_cameras, _cameras.Where(c => placed.Contains("cam:" + c.Id)).ToHashSet(), _cameras.First(c => "cam:" + c.Id == target), section > 0);
            _cameras.Clear(); _cameras.AddRange(order); RefreshCameraChoices();
        }
        FoldersEdited($"Moved {DescribeKeys(placed)}" + (FolderById(place) is { } into ? $" to {into.Name}." : "."));
    }

    partial class SceneOutlinerTree : Tree
    {
        public GoPrevisApp App = null!;
        readonly List<string> _prePressKeys = new();
        Vector2 _lastValidDropPos;
        bool _hasLastValidDropPos;
        internal string LastDropDiag = "";
        Control _notes = null!;

        public override void _Ready()
        {
            _notes = new Control { MouseFilter = MouseFilterEnum.Ignore, ClipContents = true }; _notes.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect); AddChild(_notes);
            _notes.Draw += DrawNotes; Draw += _notes.QueueRedraw;
            foreach (var editor in GetChildren(true).OfType<Popup>().Where(p => p is not PopupMenu)) editor.PopupHide += () => Callable.From(App.EndRenameInTree).CallDeferred();
        }
        internal static string KeyOf(TreeItem? item) => item?.GetMetadata(0).AsString() ?? "";

        /// <summary>Counts of folders and the shots of cameras, at the right end of the rows in view.</summary>
        void DrawNotes()
        {
            var font = GetThemeFont("font"); string last = ""; float step = 6;
            for (float y = 1; y < Size.Y; y += step)
            {
                var item = GetItemAtPosition(new Vector2(12, y)); string key = KeyOf(item); if (item == null || key == last) continue; last = key;
                bool badge = item.HasMeta("badge"); if (!badge && !item.HasMeta("count") || item.GetButtonCount(0) == 0) continue;
                var place = GetItemAreaRect(item, 0, 0); string note = item.GetMeta(badge ? "badge" : "count").AsString();
                float width = font.GetStringSize(note, fontSize: 10).X, middle = place.GetCenter().Y;
                if (badge) _notes.DrawStyleBox(new StyleBoxFlat { BgColor = new Color("5a4a88"), CornerRadiusBottomLeft = 7, CornerRadiusBottomRight = 7, CornerRadiusTopLeft = 7, CornerRadiusTopRight = 7 }, new Rect2(place.Position.X, middle - 7.5f, place.Size.X, 15));
                _notes.DrawString(font, new Vector2(place.Position.X + (place.Size.X - width) / 2, middle + 3.7f), note, fontSize: 10, modulate: new Color(badge ? "ffffff" : "8b8898"));
            }
        }

        Vector2 ResolveLocalDropPos(Vector2 atPosition)
        {
            bool Valid(Vector2 p) => p.IsFinite() && p.X >= -4f && p.X <= Size.X + 4f && p.Y >= -4f && p.Y <= Size.Y + 4f;
            if (Valid(atPosition)) return atPosition;
            if (_hasLastValidDropPos && Valid(_lastValidDropPos)) return _lastValidDropPos;
            var mouseLocal = GetLocalMousePosition();
            if (Valid(mouseLocal)) return mouseLocal;
            return atPosition;
        }

        public override void _Input(InputEvent input)
        {
            if (input is InputEventMouse mouse)
            {
                var local = GetGlobalTransformWithCanvas().AffineInverse() * mouse.Position;
                if (local.IsFinite() && local.X >= -4f && local.X <= Size.X + 4f && local.Y >= -4f && local.Y <= Size.Y + 4f)
                {
                    _lastValidDropPos = local;
                    _hasLastValidDropPos = true;
                }
            }
        }

        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventMouseMotion motion && !GetViewport().GuiIsDragging()) App.HoverOutlinerRow(KeyOf(GetItemAtPosition(motion.Position)));
            if (input is InputEventMouseButton { Pressed: true } press && GetItemAtPosition(press.Position) is { } header && KeyOf(header) is var section && IsKind(section, "sec:"))
            {
                // The arrow is the tree's own; the rest of the header does the same.
                if (press.ButtonIndex == MouseButton.Left && press.Position.X > 20) { header.Collapsed = !header.Collapsed; AcceptEvent(); return; }
                if (press.ButtonIndex == MouseButton.Right) { App.ShowSectionMenu(section, GetScreenPosition() + press.Position); AcceptEvent(); return; }
            }
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                if (mb.Pressed && !mb.CtrlPressed && !mb.ShiftPressed)
                {
                    // Pressing on one of several selected rows leaves only that one selected; dragging still takes them all.
                    _prePressKeys.Clear();
                    var targets = App.OutlinerTargets();
                    if (targets.Count > 1 && targets.Contains(KeyOf(GetItemAtPosition(mb.Position)))) _prePressKeys.AddRange(targets);
                }
                else if (!mb.Pressed && !GetViewport().GuiIsDragging())
                {
                    _prePressKeys.Clear();
                }
            }
            if (input is InputEventKey { Pressed: true, Echo: false } key)
            {
                string folder = App._selectedFolderId;
                if (key.Keycode == Key.Space && !key.CtrlPressed && !key.AltPressed) { App.SetPlaying(!App._playing); AcceptEvent(); return; }
                if (key.Keycode == Key.Delete) { App.DeleteOutlinerSelection(); AcceptEvent(); return; }
                if (key.Keycode == Key.F2) { App.OpenRenameSelectedDialog(); AcceptEvent(); return; }
                if (key.Keycode == Key.F && !key.CtrlPressed && !key.AltPressed) { if (folder != "") App.FrameFolder(folder); else App.FrameSelected(); AcceptEvent(); return; }
                if (key.Keycode == Key.G && key.CtrlPressed && key.ShiftPressed && !key.AltPressed) { App.NewFolderFromSelection(); AcceptEvent(); return; }
                if (key.Keycode == Key.G && key.CtrlPressed && !key.ShiftPressed && !key.AltPressed && App._selected != null) { App.GroupSelectedUnderNull(); AcceptEvent(); return; }
                if (key.Keycode == Key.H && !key.CtrlPressed && !key.MetaPressed)
                {
                    if (key.ShiftPressed && !key.AltPressed) { if (folder != "") App.SoloFolder(folder); else App.ToggleIsolateSelected(); AcceptEvent(); return; }
                    if (key.AltPressed && !key.ShiftPressed) { App.ShowAllHiddenObjects(); AcceptEvent(); return; }
                    if (!key.ShiftPressed && !key.AltPressed && App.FolderById(folder) is { } hiding) { App.ToggleFolderHidden(hiding); AcceptEvent(); return; }
                    if (!key.ShiftPressed && !key.AltPressed && App._selected != null) { App.ToggleObjectVisibility(App._selected); AcceptEvent(); return; }
                }
            }
        }

        static List<string> DraggedKeys(Variant data)
        {
            if (data.VariantType != Variant.Type.Dictionary) return new();
            var dict = data.AsGodotDictionary();
            return dict.ContainsKey("goprevis_outliner_keys") ? dict["goprevis_outliner_keys"].AsGodotArray().Select(k => k.AsString()).ToList() : new();
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            string key = KeyOf(GetItemAtPosition(atPosition));
            if (key == "" || !App.KeyExists(key)) return default;
            var marked = App.OutlinerTargets();
            var dragged = _prePressKeys.Contains(key) ? _prePressKeys.ToList() : marked.Contains(key) ? marked : new List<string> { key };

            var pill = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var style = new StyleBoxFlat { BgColor = new Color("282633"), BorderColor = new Color("8c72d8") };
            style.SetBorderWidthAll(1); style.SetCornerRadiusAll(5); style.SetContentMarginAll(4);
            pill.AddThemeStyleboxOverride("panel", style);
            var lbl = new Label { Text = "↳ " + App.DescribeKeys(dragged), MouseFilter = MouseFilterEnum.Ignore };
            lbl.AddThemeFontSizeOverride("font_size", 11);
            pill.AddChild(lbl);
            SetDragPreview(pill);
            LastDropDiag = $"getDrag(pos={atPosition},key={key},cnt={dragged.Count},pre={_prePressKeys.Count})";
            return new Godot.Collections.Dictionary { { "goprevis_outliner_keys", new Godot.Collections.Array(dragged.Select(k => Variant.From(k))) } };
        }

        int ResolveDropSection(TreeItem? item, Vector2 atPosition)
        {
            if (item == null) return -100;
            var rect = GetItemAreaRect(item);
            if (rect.Size.Y > 1f)
            {
                float rel = (atPosition.Y - rect.Position.Y) / rect.Size.Y;
                if (rel < 0.22f) return -1;
                if (rel > 0.78f) return 1;
                return 0;
            }
            int godotSec = GetDropSectionAtPosition(atPosition);
            return godotSec is -1 or 0 or 1 ? godotSec : 0;
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            var dragged = DraggedKeys(data);
            if (dragged.Count == 0) return false;
            var pos = ResolveLocalDropPos(atPosition);
            if (pos.IsFinite() && pos.X >= -4f && pos.X <= Size.X + 4f && pos.Y >= -4f && pos.Y <= Size.Y + 4f)
            {
                _lastValidDropPos = pos;
                _hasLastValidDropPos = true;
            }
            var target = GetItemAtPosition(pos);
            return App.CanDropOnOutliner(dragged, KeyOf(target), ResolveDropSection(target, pos));
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            _prePressKeys.Clear();
            var dragged = DraggedKeys(data);
            if (dragged.Count == 0) return;
            var pos = ResolveLocalDropPos(atPosition);
            _hasLastValidDropPos = false;
            var target = GetItemAtPosition(pos); string targetKey = KeyOf(target); int section = ResolveDropSection(target, pos);
            LastDropDiag += $" -> drop(raw={atPosition},pos={pos},drag={dragged.Count},target={targetKey},sec={section})";
            App.DropOnOutliner(dragged, targetKey, section);
        }
    }
}
