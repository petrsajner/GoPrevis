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
    bool SelectedTargetLocked => (_selected?.Data.Locked == true) || (_selectedCamera?.Locked == true);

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
        lockPopup.AddItem("Show all hidden objects", 2);
        lockPopup.IdPressed += id =>
        {
            if (IsBusy) return;
            switch (id)
            {
                case 0: LockEnvironmentObjects(); break;
                case 1: UnlockAllSceneItems(); break;
                case 2: ShowAllHiddenObjects(); break;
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
        if (_outliner == null) return;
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
            item.SetText(0, label);
            item.SetMetadata(0, key);
            item.SetIcon(0, OutlinerTypeIcon(entry));
            item.SetTooltipText(0, OutlinerEntryTooltip(entry));

            if (!entry.Data.Visible) item.SetCustomColor(0, new Color("747380"));
            else if (entry.Data.Locked) item.SetCustomColor(0, new Color("b0a7ac"));

            item.AddButton(0, entry.Data.Visible ? UiIcon("eye_on", new Color("8c8b99")) : UiIcon("eye_off", new Color("e0965c")), 0, false, entry.Data.Visible ? "Hide object" : "Show object");
            item.AddButton(0, entry.Data.Locked ? UiIcon("lock_closed", new Color("ef817d")) : UiIcon("lock_open", new Color("555463")), 1, false, entry.Data.Locked ? "Unlock object" : "Lock object against accidental drag");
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
            _outlinerHeaderLabel.Text = lockedCount > 0 ? $"SCENE OUTLINER · {_entries.Count + _cameras.Count} ({lockedCount} locked)" : $"SCENE OUTLINER · {_entries.Count + _cameras.Count}";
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
        if (!entry.Data.Visible) parts.Add("Hidden");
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
        _outlinerContextMenu.AddItem("Show all hidden objects", 105);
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

        _outlinerContextMenu.AddItem("Frame (F)", 1);
        if (cam != null) _outlinerContextMenu.AddItem(_pilot && cam.Rig == _shot ? "Exit camera view (Numpad 0)" : "Enter camera view (Numpad 0)", 9);
        _outlinerContextMenu.AddItem("Rename… (F2)", 2);
        _outlinerContextMenu.AddItem("Duplicate (Ctrl+D)", 3);
        _outlinerContextMenu.AddSeparator();
        if (entry != null)
        {
            _outlinerContextMenu.AddItem(entry.Data.Visible ? "Hide" : "Show", 4);
            _outlinerContextMenu.AddItem(entry.Data.Locked ? "Unlock" : "Lock", 5);
            _outlinerContextMenu.AddItem("Place on ground", 6);
            _outlinerContextMenu.AddItem("Group under Null (Ctrl+G)", 10);
            if (entry.Data.Parent != null && !string.IsNullOrEmpty(entry.Data.Parent.TargetId))
                _outlinerContextMenu.AddItem("Detach to World", 7);
        }
        else if (cam != null)
        {
            _outlinerContextMenu.AddItem(cam.Locked ? "Unlock" : "Lock", 5);
        }
        _outlinerContextMenu.AddSeparator();
        _outlinerContextMenu.AddItem("Delete (Del)", 8);

        _outlinerContextMenu.Position = (Vector2I)screenPos;
        _outlinerContextMenu.Popup();
    }

    void HandleOutlinerContextMenuAction(long id)
    {
        if (IsBusy) return;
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
            case 7: if (_selected != null) DetachObjectParent(_selected, keepWorldPose: true); break;
            case 8: DeleteSelected(); break;
            case 9: TogglePilot(); break;
            case 10: GroupSelectedUnderNull(); break;
            case 100: AddSceneLight("point_light"); break;
            case 101: AddSceneLight("directional_light"); break;
            case 102: AddCameraFromView(false); break;
            case 103: LockEnvironmentObjects(); break;
            case 104: UnlockAllSceneItems(); break;
            case 105: ShowAllHiddenObjects(); break;
            case 106: AddNullHelper(); break;
        }
    }

    void ToggleObjectVisibility(Entry entry)
    {
        PushUndo();
        entry.Data.Visible = !entry.Data.Visible;
        entry.Node.Visible = entry.Data.Visible && entry.Data.Appearance.Opacity > 1e-6f;
        RefreshAllObjectLabels();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(entry.Data.Name + (entry.Data.Visible ? " shown." : " hidden."));
    }

    void ToggleObjectLocked(Entry entry)
    {
        PushUndo();
        entry.Data.Locked = !entry.Data.Locked;
        RefreshObjects();
        RefreshProjectDirtyState();
        Status(entry.Data.Name + (entry.Data.Locked ? " locked (protected from viewport drags)." : " unlocked."));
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
        if (hidden.Count == 0) { Status("All scene objects are already visible."); return; }
        PushUndo();
        foreach (var e in hidden) { e.Data.Visible = true; e.Node.Visible = e.Data.Appearance.Opacity > 1e-6f; }
        RefreshAllObjectLabels();
        RefreshObjects();
        RefreshProjectDirtyState();
        Status($"Shown {hidden.Count} hidden object{(hidden.Count == 1 ? "" : "s")}.");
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

        public override void _GuiInput(InputEvent input)
        {
            if (input is InputEventKey { Pressed: true, Echo: false } key)
            {
                if (key.Keycode == Key.Space && !key.CtrlPressed && !key.AltPressed) { App.SetPlaying(!App._playing); AcceptEvent(); return; }
                if (key.Keycode == Key.Delete) { App.DeleteSelected(); AcceptEvent(); return; }
                if (key.Keycode == Key.F2) { App.OpenRenameSelectedDialog(); AcceptEvent(); return; }
                if (key.Keycode == Key.F && !key.CtrlPressed && !key.AltPressed) { App.FrameSelected(); AcceptEvent(); return; }
            }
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
            SetDragPreview(new Label { Text = "↳ " + entry.Data.Name });
            return new Godot.Collections.Dictionary { { "goprevis_outliner_id", id } };
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            if (data.VariantType != Variant.Type.Dictionary) return false;
            var dict = data.AsGodotDictionary();
            if (!dict.ContainsKey("goprevis_outliner_id")) return false;
            string draggedId = dict["goprevis_outliner_id"].AsString();
            var targetItem = GetItemAtPosition(atPosition);
            if (targetItem == null) return true; // Drop onto empty space => detach to World
            string targetKey = targetItem.GetMetadata(0).AsString();
            if (!targetKey.StartsWith("obj:", StringComparison.Ordinal)) return true; // Drop near camera section => detach
            string targetId = targetKey[4..];
            return targetId != draggedId && !App.WouldCreateParentCycle(draggedId, targetId);
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (data.VariantType != Variant.Type.Dictionary) return;
            var dict = data.AsGodotDictionary();
            if (!dict.ContainsKey("goprevis_outliner_id")) return;
            string draggedId = dict["goprevis_outliner_id"].AsString();
            var dragged = App._entries.FirstOrDefault(e => e.Data.Id == draggedId);
            if (dragged == null) return;
            var targetItem = GetItemAtPosition(atPosition);
            int section = targetItem != null ? GetDropSectionAtPosition(atPosition) : -100;
            if (targetItem != null && section == 0)
            {
                string targetKey = targetItem.GetMetadata(0).AsString();
                if (targetKey.StartsWith("obj:", StringComparison.Ordinal))
                {
                    string targetId = targetKey[4..];
                    if (targetId != draggedId && !App.WouldCreateParentCycle(draggedId, targetId))
                    {
                        App.AttachObjectParent(dragged, targetId, "", keepWorldPose: true);
                        App.Select(dragged);
                        return;
                    }
                }
            }
            if (dragged.Data.Parent != null)
            {
                App.DetachObjectParent(dragged, keepWorldPose: true);
                App.Select(dragged);
            }
        }
    }
}
