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

    int OutlinerItemCount => _outlinerItems.Count;
    bool SelectedTargetLocked => (_selected != null && IsEffectivelyLocked(_selected)) || (_selectedCamera?.Locked == true);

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
        _outlinerHeaderLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _outlinerLockMenu = new MenuButton { Text = "", Icon = UiIcon("lock_closed", new Color("b9b6c7"), 12), TooltipText = "Lock environment, unlock all, or show hidden objects", FocusMode = FocusModeEnum.None };
        _outlinerLockMenu.AddThemeFontSizeOverride("font_size", 11);
        _outlinerLockMenu.AddThemeStyleboxOverride("normal", CompactStyle(new Color("222228"), 5, 2));
        _outlinerLockMenu.AddThemeStyleboxOverride("hover", CompactStyle(new Color("303039"), 5, 2));
        var lockPopup = _outlinerLockMenu.GetPopup();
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
            }
        };
        section.AddChild(Row(_outlinerHeaderLabel, _outlinerLockMenu));

        _outlinerSearch = new LineEdit { PlaceholderText = "Filter scene…", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(0, 24) };
        _outlinerSearch.AddThemeFontSizeOverride("font_size", 11);
        _outlinerSearch.TextChanged += _ => RefreshObjects();
        section.AddChild(_outlinerSearch);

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
        _outliner.AddThemeFontSizeOverride("font_size", 11);
        _outliner.AddThemeConstantOverride("v_separation", 2);
        _outliner.AddThemeConstantOverride("h_separation", 4);
        _outliner.AddThemeConstantOverride("item_margin", 12);
        var outlinerFocus = CompactStyle(new Color(0, 0, 0, 0), 0, 0);
        outlinerFocus.BorderColor = new Color("695b8f");
        outlinerFocus.SetBorderWidthAll(1);
        _outliner.AddThemeStyleboxOverride("focus", outlinerFocus);
        _outliner.ItemSelected += HandleOutlinerSelected;
        _outliner.MultiSelected += HandleOutlinerMultiSelected;
        _outliner.ItemActivated += HandleOutlinerActivated;
        _outliner.ButtonClicked += HandleOutlinerButtonClicked;
        _outliner.ItemMouseSelected += HandleOutlinerMouseSelected;
        _outliner.EmptyClicked += HandleOutlinerEmptyClicked;
        _outliner.ItemCollapsed += item =>
        {
            string key = item.GetMetadata(0).AsString();
            if (string.IsNullOrEmpty(key)) return;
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

    void RefreshObjects()
    {
        if (_restoringEntries || _outliner == null) return;
        _refreshingOutliner = true;
        _outliner.Clear();
        _outlinerItems.Clear();

        string query = (_outlinerSearch?.Text ?? "").Trim();
        bool hasQuery = query.Length > 0;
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

        bool EntryMatches(Entry e) =>
            !hasQuery
            || e.Data.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(e.Data.Parent?.BoneName) && e.Data.Parent.BoneName.Contains(query, StringComparison.OrdinalIgnoreCase))
            || e.Data.Kind.Contains(query, StringComparison.OrdinalIgnoreCase);

        bool BranchMatches(Entry e, HashSet<string> visited)
        {
            if (!visited.Add(e.Data.Id)) return false;
            if (EntryMatches(e)) return true;
            if (childrenByParent.TryGetValue(e.Data.Id, out var kids))
                foreach (var k in kids) if (BranchMatches(k, visited)) return true;
            return false;
        }

        var rootItem = _outliner.CreateItem();
        var rendered = new HashSet<string>(StringComparer.Ordinal);

        void AddEntryNode(TreeItem parentItem, Entry entry)
        {
            if (!rendered.Add(entry.Data.Id)) return;
            if (hasQuery && !BranchMatches(entry, new HashSet<string>(StringComparer.Ordinal))) return;

            string key = "obj:" + entry.Data.Id;
            var item = _outliner.CreateItem(parentItem);
            string label = entry.Data.Name;
            if (!string.IsNullOrEmpty(entry.Data.Parent?.BoneName)) label += $"  [{entry.Data.Parent.BoneName}]";
            bool effVisible = entry.Shown, ownVisible = OwnVisible(entry);
            bool effLocked = IsEffectivelyLocked(entry);
            bool isSoloTarget = IsSoloActive && _isolatedIds.Contains(entry.Data.Id);
            if (isSoloTarget) label += "  [SOLO]";
            item.SetText(0, label);
            item.SetMetadata(0, key);
            item.SetIcon(0, OutlinerTypeIcon(entry));
            item.SetTooltipText(0, OutlinerEntryTooltip(entry));

            if (!effVisible) item.SetCustomColor(0, new Color("747380"));
            else if (isSoloTarget) item.SetCustomColor(0, new Color("ffdf7a"));
            else if (effLocked) item.SetCustomColor(0, new Color("b0a7ac"));

            Texture2D eyeIcon = !ownVisible ? UiIcon("eye_off", new Color("e0965c"))
                : !effVisible ? UiIcon("eye_off", new Color("6e6d7a"))
                : UiIcon("eye_on", new Color("8c8b99"));
            string eyeTip = effVisible && ownVisible ? "Hide object (H)" : (ownVisible ? "" : "Show object (H)\n") + VisibilitySource(entry);
            Texture2D lockIcon = entry.Data.Locked ? UiIcon("lock_closed", new Color("ef817d"))
                : effLocked ? UiIcon("lock_closed", new Color("8a6a6c"))
                : UiIcon("lock_open", new Color("555463"));
            string lockTip = entry.Data.Locked ? "Unlock object"
                : effLocked ? "Locked by parent"
                : "Lock object against accidental drag";
            item.AddButton(0, eyeIcon, 0, false, eyeTip);
            item.AddButton(0, lockIcon, 1, false, lockTip);
            item.Collapsed = !hasQuery && _outlinerCollapsedIds.Contains(key);
            _outlinerItems[key] = item;

            if (childrenByParent.TryGetValue(entry.Data.Id, out var kids))
                foreach (var child in kids) AddEntryNode(item, child);
        }

        foreach (var root in roots) AddEntryNode(rootItem, root);
        // Render any leftover entries (e.g. if a loaded file had a malformed cycle)
        foreach (var e in _entries) if (!rendered.Contains(e.Data.Id)) AddEntryNode(rootItem, e);

        foreach (var cam in _cameras)
        {
            if (hasQuery && !cam.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !"camera".Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            string key = "cam:" + cam.Id;
            bool isActive = cam.Rig == _shot;
            var item = _outliner.CreateItem(rootItem);
            item.SetText(0, cam.Name);
            item.SetMetadata(0, key);
            item.SetIcon(0, UiIcon("camera", isActive ? new Color("c3aeff") : new Color("8b87a0")));
            item.SetTooltipText(0, cam.Name + (isActive ? " · Active shot camera" : " · Click target icon to activate") + (cam.Locked ? " · Locked" : ""));
            if (isActive) item.SetCustomColor(0, new Color("e4dbff"));
            else if (cam.Locked) item.SetCustomColor(0, new Color("b0a7ac"));

            item.AddButton(0, isActive ? UiIcon("cam_active", new Color("b3a1ef")) : UiIcon("cam_inactive", new Color("6e6c7c")), 0, false, isActive ? "Active shot camera" : "Set as active shot camera");
            item.AddButton(0, cam.Locked ? UiIcon("lock_closed", new Color("ef817d")) : UiIcon("lock_open", new Color("555463")), 1, false, cam.Locked ? "Unlock camera" : "Lock camera against accidental drag");
            _outlinerItems[key] = item;
        }

        if (_outlinerHeaderLabel != null)
        {
            int lockedCount = _entries.Count(e => e.Data.Locked) + _cameras.Count(c => c.Locked);
            string suffix = IsSoloActive ? " · SOLO" : "";
            _outlinerHeaderLabel.Text = lockedCount > 0 ? $"SCENE OUTLINER · {_entries.Count + _cameras.Count} ({lockedCount} locked){suffix}" : $"SCENE OUTLINER · {_entries.Count + _cameras.Count}{suffix}";
        }

        SyncOutlinerSelection(force: true);
        _refreshingOutliner = false;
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
        parts.Add("Drag onto another item to parent · Double-click to frame · Right-click for menu");
        return string.Join("\n", parts);
    }

    void SyncOutlinerSelection(bool force = false)
    {
        if (_outliner == null || (_syncingFromOutliner && !force)) return;
        bool was = _refreshingOutliner;
        _refreshingOutliner = true;
        _outliner.DeselectAll();
        if (_selected != null && _outlinerItems.TryGetValue("obj:" + _selected.Data.Id, out var objItem))
        {
            objItem.Select(0);
            _outliner.ScrollToItem(objItem);
        }
        else if (_selectedCamera != null && _outlinerItems.TryGetValue("cam:" + _selectedCamera.Id, out var camItem))
        {
            camItem.Select(0);
            _outliner.ScrollToItem(camItem);
        }
        foreach (string extraId in _multiSelectedIds)
        {
            if (_outlinerItems.TryGetValue("obj:" + extraId, out var extraItem))
                extraItem.Select(0);
        }
        _refreshingOutliner = was;
    }

    void HandleOutlinerSelected()
    {
        if (_refreshingOutliner || _outliner == null) return;
        var item = _outliner.GetSelected();
        if (item == null) return;
        string key = item.GetMetadata(0).AsString();
        _timeline.ClearKeySelection();
        SelectByOutlinerKey(key, additive: false);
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
        var chosenObjs = new List<string>();
        string? chosenCam = null;
        TreeItem? cur = _outliner.GetNextSelected(null);
        while (cur != null)
        {
            string k = cur.GetMetadata(0).AsString();
            if (k.StartsWith("obj:", StringComparison.Ordinal)) chosenObjs.Add(k[4..]);
            else if (k.StartsWith("cam:", StringComparison.Ordinal)) chosenCam = k[4..];
            cur = _outliner.GetNextSelected(cur);
        }
        _syncingFromOutliner = true;
        try
        {
            _timeline.ClearKeySelection();
            if (_outlinerLastClickedKey.StartsWith("cam:", StringComparison.Ordinal) && chosenCam != null)
            {
                var cam = _cameras.FirstOrDefault(c => c.Id == _outlinerLastClickedKey[4..]) ?? _cameras.FirstOrDefault(c => c.Id == chosenCam);
                if (cam != null) { _multiSelectedIds.Clear(); SelectCamera(cam); return; }
            }
            if (chosenObjs.Count > 0)
            {
                _multiSelectedIds.Clear();
                foreach (var id in chosenObjs) _multiSelectedIds.Add(id);
                string primaryId = _outlinerLastClickedKey.StartsWith("obj:", StringComparison.Ordinal) && _multiSelectedIds.Contains(_outlinerLastClickedKey[4..])
                    ? _outlinerLastClickedKey[4..] : chosenObjs[^1];
                var primary = _entries.FirstOrDefault(e => e.Data.Id == primaryId);
                if (primary != null) Select(primary, keepMultiSelection: true);
            }
            else if (chosenCam != null)
            {
                var cam = _cameras.FirstOrDefault(c => c.Id == chosenCam);
                if (cam != null) { _multiSelectedIds.Clear(); SelectCamera(cam); }
            }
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
    }

    void HandleOutlinerActivated()
    {
        if (_outliner == null) return;
        var item = _outliner.GetSelected();
        if (item == null) return;
        string key = item.GetMetadata(0).AsString();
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
        if (key.StartsWith("obj:", StringComparison.Ordinal))
        {
            var entry = _entries.FirstOrDefault(e => e.Data.Id == key[4..]);
            if (entry == null) return;
            if (id == 0) ToggleObjectVisibility(entry);
            else if (id == 1) ToggleObjectLocked(entry);
        }
        else if (key.StartsWith("cam:", StringComparison.Ordinal))
        {
            var cam = _cameras.FirstOrDefault(c => c.Id == key[4..]);
            if (cam == null) return;
            if (id == 0) { SelectCamera(cam); Status("Active camera: " + cam.Name); }
            else if (id == 1) ToggleCameraLocked(cam);
        }
    }

    void HandleOutlinerMouseSelected(Vector2 position, long mouseButtonIndex)
    {
        if (mouseButtonIndex != (long)MouseButton.Right || _outliner == null || _outlinerContextMenu == null) return;
        var item = _outliner.GetItemAtPosition(position);
        if (item == null) return;
        _outlinerContextKey = item.GetMetadata(0).AsString();
        // Keep existing multi-selection when right-clicking an already selected object.
        if (!(_outlinerContextKey.StartsWith("obj:", StringComparison.Ordinal) && HasMultiObjectSelection && _multiSelectedIds.Contains(_outlinerContextKey[4..])))
            SelectByOutlinerKey(_outlinerContextKey, additive: false);
        ShowOutlinerContextMenu(_outliner.GetScreenPosition() + position);
    }

    void HandleOutlinerEmptyClicked(Vector2 position, long mouseButtonIndex)
    {
        if (mouseButtonIndex == (long)MouseButton.Left) { _multiSelectedIds.Clear(); Select(null); return; }
        if (mouseButtonIndex != (long)MouseButton.Right || _outlinerContextMenu == null) return;
        _outlinerContextKey = "";
        _outlinerContextMenu.Clear();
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

    void ShowOutlinerContextMenu(Vector2 screenPos)
    {
        if (_outlinerContextMenu == null) return;
        _outlinerContextMenu.Clear();
        bool isObj = _outlinerContextKey.StartsWith("obj:", StringComparison.Ordinal);
        Entry? entry = isObj ? _entries.FirstOrDefault(e => e.Data.Id == _outlinerContextKey[4..]) : null;
        CameraEntry? cam = !isObj && _outlinerContextKey.StartsWith("cam:", StringComparison.Ordinal)
            ? _cameras.FirstOrDefault(c => c.Id == _outlinerContextKey[4..]) : null;
        if (entry == null && cam == null) return;

        bool multi = entry != null && HasMultiObjectSelection && _multiSelectedIds.Contains(entry.Data.Id);
        int multiCount = multi ? SelectedEntries().Count : 1;
        string groupSuffix = multi ? $" ({multiCount})" : "";

        _outlinerContextMenu.AddItem("Frame (F)", 1);
        if (cam != null) _outlinerContextMenu.AddItem(_pilot && cam.Rig == _shot ? "Exit camera view (Numpad 0)" : "Enter camera view (Numpad 0)", 9);
        if (!multi) _outlinerContextMenu.AddItem("Rename… (F2)", 2);
        _outlinerContextMenu.AddItem("Duplicate" + groupSuffix + " (Ctrl+D)", 3);
        _outlinerContextMenu.AddSeparator();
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
        _outlinerContextMenu.AddSeparator();
        _outlinerContextMenu.AddItem("Delete" + groupSuffix + " (Del)", 8);

        _outlinerContextMenu.Position = (Vector2I)screenPos;
        _outlinerContextMenu.Popup();
    }

    void HandleOutlinerContextMenuAction(long id)
    {
        if(OperationRunning()||HandleStateMenu(id))return;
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
            case 8: DeleteSelected(); break;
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
        PushUndo();
        camera.Locked = !camera.Locked;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(camera.Name + (camera.Locked ? " locked." : " unlocked."));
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
        int count = _entries.Count(e => e.Data.Locked) + _cameras.Count(c => c.Locked);
        if (count == 0) { Status("All scene items are already unlocked."); return; }
        PushUndo();
        foreach (var e in _entries) e.Data.Locked = false;
        foreach (var c in _cameras) c.Locked = false;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"Unlocked {count} scene item{(count == 1 ? "" : "s")}.");
    }

    void ShowAllHiddenObjects()
    {
        var hidden = _entries.Where(e => !e.Data.Visible).ToList();
        bool wasSolo = IsSoloActive;
        if (hidden.Count == 0 && !wasSolo) { Status("All scene objects are already visible."); return; }
        PushUndo();
        _isolatedIds.Clear();
        foreach (var e in hidden) e.Data.Visible = true;
        ApplyEffectiveVisibilityToAllEntries();
        RefreshAllObjectLabels();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(wasSolo && hidden.Count == 0
            ? "Exited Solo mode — all objects visible."
            : $"Shown {hidden.Count} hidden object{(hidden.Count == 1 ? "" : "s")}" + (wasSolo ? " and exited Solo mode." : "."));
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

    void OpenRenameSelectedDialog()
    {
        string current = _selected?.Data.Name ?? _selectedCamera?.Name ?? "";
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
            string trimmed = input.Text.Trim();
            if (!string.IsNullOrEmpty(trimmed) && trimmed != current)
            {
                PushUndo();
                if (_selected != null) { _selected.Data.Name = trimmed; _name.Text = trimmed; RefreshAllObjectLabels(); }
                else if (_selectedCamera != null) { _selectedCamera.Name = trimmed; _name.Text = trimmed; RefreshCameraChoices(); RefreshAllObjectLabels(); }
                RefreshObjects();
                RefreshTimelineSize();
                RefreshProjectDirtyState();
                Status("Renamed to " + trimmed + ".");
            }
            dialog.QueueFree();
        }
        input.TextSubmitted += _ => Apply();
        dialog.Confirmed += Apply;
        dialog.Canceled += () => { if (!handled) { handled = true; dialog.QueueFree(); } };
        dialog.PopupCentered(new Vector2I(360, 130));
        input.GrabFocus();
    }

    partial class SceneOutlinerTree : Tree
    {
        public GoPrevisApp App = null!;
        readonly List<string> _prePressMultiIds = new();
        Vector2 _lastValidDropPos;
        bool _hasLastValidDropPos;
        internal string LastDropDiag = "";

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
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                if (mb.Pressed && !mb.CtrlPressed && !mb.ShiftPressed)
                {
                    _prePressMultiIds.Clear();
                    var hitItem = GetItemAtPosition(mb.Position);
                    if (hitItem != null && hitItem.GetMetadata(0).AsString() is string k && k.StartsWith("obj:", StringComparison.Ordinal))
                    {
                        string hitId = k[4..];
                        if (App.HasMultiObjectSelection && App._multiSelectedIds.Contains(hitId))
                        {
                            foreach (var sel in App.SelectedEntries())
                                if (!App.HasSelectedAncestor(sel)) _prePressMultiIds.Add(sel.Data.Id);
                        }
                    }
                }
                else if (!mb.Pressed && !GetViewport().GuiIsDragging())
                {
                    _prePressMultiIds.Clear();
                }
            }
            if (input is InputEventKey { Pressed: true, Echo: false } key)
            {
                if (key.Keycode == Key.Space && !key.CtrlPressed && !key.AltPressed) { App.SetPlaying(!App._playing); AcceptEvent(); return; }
                if (key.Keycode == Key.Delete) { App.DeleteSelected(); AcceptEvent(); return; }
                if (key.Keycode == Key.F2) { App.OpenRenameSelectedDialog(); AcceptEvent(); return; }
                if (key.Keycode == Key.F && !key.CtrlPressed && !key.AltPressed) { App.FrameSelected(); AcceptEvent(); return; }
                if (key.Keycode == Key.G && key.CtrlPressed && !key.ShiftPressed && !key.AltPressed && App._selected != null) { App.GroupSelectedUnderNull(); AcceptEvent(); return; }
                if (key.Keycode == Key.H && !key.CtrlPressed && !key.MetaPressed)
                {
                    if (key.ShiftPressed && !key.AltPressed) { App.ToggleIsolateSelected(); AcceptEvent(); return; }
                    if (key.AltPressed && !key.ShiftPressed) { App.ShowAllHiddenObjects(); AcceptEvent(); return; }
                    if (!key.ShiftPressed && !key.AltPressed && App._selected != null) { App.ToggleObjectVisibility(App._selected); AcceptEvent(); return; }
                }
            }
        }

        List<string> CollectDraggedIds(Variant data)
        {
            var ids = new List<string>();
            if (data.VariantType != Variant.Type.Dictionary) return ids;
            var dict = data.AsGodotDictionary();
            if (dict.ContainsKey("goprevis_outliner_ids"))
            {
                foreach (var item in dict["goprevis_outliner_ids"].AsGodotArray())
                {
                    string s = item.AsString();
                    if (!string.IsNullOrEmpty(s) && !ids.Contains(s)) ids.Add(s);
                }
            }
            if (ids.Count == 0 && dict.ContainsKey("goprevis_outliner_id"))
            {
                string single = dict["goprevis_outliner_id"].AsString();
                if (!string.IsNullOrEmpty(single)) ids.Add(single);
            }
            return ids;
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            var item = GetItemAtPosition(atPosition);
            if (item == null) return default;
            string key = item.GetMetadata(0).AsString();
            if (!key.StartsWith("obj:", StringComparison.Ordinal)) return default;
            string id = key[4..];
            var entry = App._entries.FirstOrDefault(e => e.Data.Id == id);
            if (entry == null) return default;

            var draggedIds = new Godot.Collections.Array();
            if (_prePressMultiIds.Count > 1 && _prePressMultiIds.Contains(id))
            {
                foreach (string mid in _prePressMultiIds) draggedIds.Add(mid);
            }
            else if (App.HasMultiObjectSelection && App._multiSelectedIds.Contains(id))
            {
                foreach (var sel in App.SelectedEntries())
                {
                    if (App.HasSelectedAncestor(sel)) continue;
                    draggedIds.Add(sel.Data.Id);
                }
            }
            if (draggedIds.Count == 0) draggedIds.Add(id);

            string previewText = draggedIds.Count > 1 ? $"↳ {draggedIds.Count} objects" : "↳ " + entry.Data.Name;
            var pill = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            var style = new StyleBoxFlat { BgColor = new Color("282633"), BorderColor = new Color("8c72d8") };
            style.SetBorderWidthAll(1); style.SetCornerRadiusAll(5); style.SetContentMarginAll(4);
            pill.AddThemeStyleboxOverride("panel", style);
            var lbl = new Label { Text = previewText, MouseFilter = MouseFilterEnum.Ignore };
            lbl.AddThemeFontSizeOverride("font_size", 11);
            pill.AddChild(lbl);
            SetDragPreview(pill);
            LastDropDiag = $"getDrag(pos={atPosition},id={id},cnt={draggedIds.Count},pre={_prePressMultiIds.Count})";
            return new Godot.Collections.Dictionary
            {
                { "goprevis_outliner_id", id },
                { "goprevis_outliner_ids", draggedIds }
            };
        }

        int ResolveDropSection(TreeItem? item, Vector2 atPosition)
        {
            if (item == null) return -100;
            var rect = GetItemAreaRect(item);
            if (rect.Size.Y > 1f)
            {
                float rel = (atPosition.Y + GetScroll().Y - rect.Position.Y) / rect.Size.Y;
                if (rel < 0.22f) return -1;
                if (rel > 0.78f) return 1;
                return 0;
            }
            int godotSec = GetDropSectionAtPosition(atPosition);
            return godotSec is -1 or 0 or 1 ? godotSec : 0;
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            var draggedIds = CollectDraggedIds(data);
            if (draggedIds.Count == 0) return false;
            var pos = ResolveLocalDropPos(atPosition);
            if (pos.IsFinite() && pos.X >= -4f && pos.X <= Size.X + 4f && pos.Y >= -4f && pos.Y <= Size.Y + 4f)
            {
                _lastValidDropPos = pos;
                _hasLastValidDropPos = true;
            }
            var targetItem = GetItemAtPosition(pos);
            if (targetItem == null) return true; // Drop onto empty space => detach to World
            string targetKey = targetItem.GetMetadata(0).AsString();
            if (!targetKey.StartsWith("obj:", StringComparison.Ordinal)) return true; // Drop near camera section => detach
            string targetId = targetKey[4..];
            int section = ResolveDropSection(targetItem, pos);
            if (section == 0)
                return draggedIds.Any(id => id != targetId && !App.ParentChoiceMakesCycle(id, targetId));
            // Dropping between siblings (section -1 or 1): target's parent (or World) becomes the new parent.
            var targetEntry = App._entries.FirstOrDefault(e => e.Data.Id == targetId);
            string? siblingParent = targetEntry?.Data.Parent?.TargetId;
            if (string.IsNullOrEmpty(siblingParent)) return true;
            return draggedIds.Any(id => id != siblingParent && !App.ParentChoiceMakesCycle(id, siblingParent));
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            _prePressMultiIds.Clear();
            var draggedIds = CollectDraggedIds(data);
            if (draggedIds.Count == 0) return;
            var draggedEntries = draggedIds
                .Select(id => App._entries.FirstOrDefault(e => e.Data.Id == id))
                .Where(e => e != null)
                .Cast<Entry>()
                .ToList();
            if (draggedEntries.Count == 0) return;

            var pos = ResolveLocalDropPos(atPosition);
            _hasLastValidDropPos = false;
            var targetItem = GetItemAtPosition(pos);
            int section = ResolveDropSection(targetItem, pos);
            LastDropDiag += $" -> drop(raw={atPosition},pos={pos},drag={draggedEntries.Count},target={targetItem?.GetMetadata(0).AsString() ?? "<null>"},sec={section})";
            if (targetItem != null)
            {
                string targetKey = targetItem.GetMetadata(0).AsString();
                if (targetKey.StartsWith("obj:", StringComparison.Ordinal))
                {
                    string targetId = targetKey[4..];
                    var targetEntry = App._entries.FirstOrDefault(e => e.Data.Id == targetId);
                    if (section == 0 && targetEntry != null)
                    {
                        var valid = draggedEntries.Where(e => e.Data.Id != targetId && !App.ParentChoiceMakesCycle(e.Data.Id, targetId)).ToList();
                        if (valid.Count > 0)
                        {
                            App.PushUndo();
                            foreach (var e in valid) App.AttachObjectParent(e, targetId, "", keepWorldPose: true, pushUndo: false);
                            App.SelectEntries(valid, valid.Count > 1 ? $"Attached {valid.Count} objects to {targetEntry.Data.Name}." : null);
                            return;
                        }
                    }
                    else if ((section == -1 || section == 1) && targetEntry != null)
                    {
                        string? newParentId = targetEntry.Data.Parent?.TargetId;
                        var valid = draggedEntries
                            .Where(e => e.Data.Id != targetId && (string.IsNullOrEmpty(newParentId) || (e.Data.Id != newParentId && !App.ParentChoiceMakesCycle(e.Data.Id, newParentId))))
                            .ToList();
                        if (valid.Count > 0)
                        {
                            App.PushUndo();
                            foreach (var e in valid)
                            {
                                string? curParent = e.Data.Parent?.TargetId;
                                if (string.IsNullOrEmpty(newParentId))
                                {
                                    if (!string.IsNullOrEmpty(curParent)) App.DetachObjectParent(e, keepWorldPose: true, pushUndo: false);
                                }
                                else if (curParent != newParentId)
                                {
                                    App.AttachObjectParent(e, newParentId, "", keepWorldPose: true, pushUndo: false);
                                }
                            }
                            App.ReorderEntriesRelativeTo(valid, targetEntry, insertAfter: section == 1);
                            App.RefreshObjects();
                            App.RefreshTimelineSize();
                            App.RefreshProjectDirtyState();
                            App.SelectEntries(valid, valid.Count > 1 ? $"Reordered {valid.Count} objects." : $"Moved {valid[0].Data.Name}.");
                            return;
                        }
                    }
                }
            }

            var attached = draggedEntries.Where(e => e.Data.Parent != null).ToList();
            if (attached.Count > 0)
            {
                App.PushUndo();
                foreach (var e in attached) App.DetachObjectParent(e, keepWorldPose: true, pushUndo: false);
                App.SelectEntries(attached, attached.Count > 1 ? $"Detached {attached.Count} objects to world space." : null);
            }
        }
    }
}
