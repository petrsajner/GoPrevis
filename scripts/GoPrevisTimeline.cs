using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>Compact object tracks with grouped XYZ transform channels.</summary>
    partial class TimelineView : Control
    {
        public GoPrevisApp App = null!;
        private const float RowHeight = 24;
        /// <summary>Lies over the keys and draws the motion, path, hand-over or camera move of each row; otherwise it lists every track on its own row.</summary>
        internal bool MotionOnly;
        internal Rect2 TimeColumn => new(Left, 0, TrackWidth, Size.Y);
        private float Left => LaneLabelWidth(Size.X);
        private float Top => MotionOnly ? 0 : 2;
        private const double KeyTolerance = .00001;
        private readonly HashSet<string> _expanded = new();
        private Entry? _dragEntry, _dragPathEntry, _dragKeyEntry;
        private CameraEntry? _dragKeyCamera;
        private MotionClipData? _dragClip;
        private PropertyAnimationData? _clipPropertySnapshot;
        private readonly Dictionary<string,double> _clipBlendSnapshot=new();
        private int _dragPathIndex;
        private enum ClipDrag { Move, In, Out }
        private ClipDrag _clipDrag;
        private bool _scrubbing, _hasDragged, _dragKey, _dragPoseKey;
        private double _start, _length, _offset, _pathKeyStart, _keyOriginalTime, _lastKeyTime;
        private float _dragX;
        private string _dragKeyChannel = "All";
        private string _selectedKeyTarget = "", _selectedKeyChannel = "";
        private double _selectedKeyTime = double.NaN;
        private float TrackWidth => Math.Max(1, Size.X - Left - 12);
        private float X(double seconds) => Left + TrackWidth * (float)((seconds-ViewStart) / ViewDuration);
        private double Seconds(float x) => Math.Clamp(ViewStart+(x - Left) / TrackWidth * ViewDuration, 0, App._duration);
        private double Snap(double seconds) => Math.Clamp(Math.Round(seconds * App._fps) / App._fps, 0, App._duration);

        private sealed record TrackRow(string Kind, string Label, Entry? Object = null,
            CameraEntry? Camera = null, string Channel = "All", bool Child = false)
        {
            public string Target => Kind=="None"?"":Kind=="Pose"?"pose:"+Object!.Data.Id:Camera != null ? "camera:" + Camera.Id : "object:" + Object!.Data.Id;
        }

        private List<TrackRow> Rows
        {
            get
            {
                var rows = new List<TrackRow>();
                if (MotionOnly)
                {
                    // One entry per row of the keys, so both have the same index.
                    var entries = new Dictionary<string, Entry>(StringComparer.Ordinal); foreach (var entry in App._entries) entries[entry.Data.Id] = entry;
                    foreach (var shown in App._animationRows)
                    {
                        var entry = shown.Lane is "" or "CameraMove" ? null : entries.GetValueOrDefault(shown.TargetId); var camera = shown.Lane == "CameraMove" ? App._cameras.FirstOrDefault(c => c.Id == shown.TargetId) : null;
                        rows.Add(entry == null && camera == null ? new TrackRow("None", "") : new TrackRow(shown.Lane, shown.Label, entry, camera));
                    }
                    return rows;
                }
                foreach (CameraEntry camera in App._cameras)
                {
                    rows.Add(new TrackRow("Transform", camera.Name, Camera: camera));
                    if (_expanded.Contains("camera:" + camera.Id))
                        foreach (string channel in new[] { "Position", "Rotation", "Scale", "Lens" })
                            rows.Add(new TrackRow("Transform", channel == "Lens" ? "Focal length" : channel,
                                Camera: camera, Channel: channel, Child: true));
                }
                foreach (Entry entry in App._entries)
                {
                    bool motion = entry.Node is RiggedActor || entry.NativeTrack!=null || entry.Data.MotionClips.Count > 0 || entry.Player != null && entry.Animation!="";
                    if (motion) rows.Add(new TrackRow("Motion", entry.Data.Name + " · Motion", Object: entry));
                    if (entry.Data.Attachments.Count > 0) rows.Add(new TrackRow("HandOver", entry.Data.Name + " · held by", Object: entry));
                    if (entry.Data.Path.Points.Count > 0)
                        rows.Add(new TrackRow("Path", entry.Data.Name + " · Path", Object: entry));
                    rows.Add(new TrackRow("Transform", motion ? "Transform" : entry.Data.Name,
                        Object: entry, Child: false));
                    if (_expanded.Contains("object:" + entry.Data.Id))
                        foreach (string channel in new[] { "Position", "Rotation", "Scale" })
                            rows.Add(new TrackRow("Transform", channel, Object: entry, Channel: channel, Child: true));
                    if(entry.Node is RiggedActor||entry.NativeTrack!=null)
                    {
                        rows.Add(new TrackRow("Pose","Pose corrections",Object:entry));
                        if(_expanded.Contains("pose:"+entry.Data.Id))
                        {
                            var data=entry.Data.PoseCorrections;
                            if(data.Root.Count>0)rows.Add(new TrackRow("Pose","Pelvis offset",Object:entry,Channel:"Root",Child:true));
                            foreach(string bone in (entry.Node is RiggedActor human?human.PoseBoneNames:entry.NativeTrack!.PoseBoneNames).Concat(data.Bones.Keys).Distinct())
                                if(data.Bones.TryGetValue(bone,out var keys)&&keys.Count>0)
                                    rows.Add(new TrackRow("Pose",PoseBoneLabel(bone),Object:entry,Channel:bone,Child:true));
                        }
                    }
                }
                return rows;
            }
        }

        public void UpdateMinimumHeight()
        {
            if (App == null) return;
            if (MotionOnly) { CustomMinimumSize = Vector2.Zero; if (App._animationContentStamp != App.AnimationContentStamp()) App.RefreshAnimationWorkspace(); }
            else CustomMinimumSize = new Vector2(0, Top + Rows.Count * RowHeight + 14);
            QueueRedraw();
        }
        public void ExpandObject(string id)
        { _expanded.Add("object:"+id);UpdateMinimumHeight();ScrollGroupIntoView("object:"+id); }
        public void ExpandPoseCorrections(string id)
        { _expanded.Add("pose:"+id);UpdateMinimumHeight();ScrollGroupIntoView("pose:"+id); }
        internal Rect2 PoseCorrectionRowRect(string entryId,string channel="All")
        {
            int row=Rows.FindIndex(r=>r.Kind=="Pose"&&r.Object?.Data.Id==entryId&&r.Channel==channel);
            return row<0?new Rect2():new Rect2(Left,Top+row*RowHeight+2,TrackWidth,19);
        }
        void ScrollGroupIntoView(string target)
        {
            Callable.From(()=>{if(GetParent() is not ScrollContainer scroll)return;var rows=Rows;int start=rows.FindIndex(r=>r.Target==target&&(r.Kind=="Transform"||r.Kind=="Pose")&&!r.Child);if(start<0)return;int count=rows[start].Kind=="Pose"?rows.Skip(start).TakeWhile(r=>r.Target==target).Count():rows[start].Camera!=null?5:4;scroll.ScrollVertical=(int)Math.Max(0,Top+(start+count)*RowHeight-scroll.Size.Y);}).CallDeferred();
        }

        public override void _Ready()
        {
            FocusMode=FocusModeEnum.All;
            ClipContents=true;
            TooltipText = "Select a clip, key or track and press Delete to remove its animation. Right-click a clip for Duplicate, Copy, Paste or Delete. Ctrl/Shift adds keys. Drag the ruler to scrub; clip edges trim IN/OUT. Grey blocks show unused recorded source data.";
            UpdateMinimumHeight();
        }

        bool Dragging => _dragClip != null || _dragPathEntry != null || _dragKey || _scrubbing || _marquee || _navigationPanning || _handOverDrag != null;
        /// <summary>Over the keys only the bars take the mouse. Everything else belongs to the keys below.</summary>
        public override bool _HasPoint(Vector2 point)
        {
            if (!new Rect2(Vector2.Zero, Size).HasPoint(point)) return false; if (!MotionOnly || Dragging) return true;
            if (point.X < Left || App._animationDope?.KeyUnder(point) == true) return false;
            int index = (int)Math.Floor(point.Y / RowHeight); return index >= 0 && index < App._animationRows.Count && App._animationRows[index].Lane != "" && HitTimelineItem(Rows, index, point.X);
        }
        internal void SelectLane(int index, bool menu, Vector2 at)
        {
            var rows = Rows; if (index < 0 || index >= rows.Count || rows[index].Kind == "None") return;
            GrabFocus(); if (rows[index].Kind == "HandOver") { App.Select(rows[index].Object); App.ShowInspectorSection("Object"); return; }
            if (rows[index].Kind == "CameraMove") SelectCameraMove(rows[index].Camera!); else SelectTrack(rows[index]);
            if (menu) ShowItemMenu(at);
        }
        internal void DeleteAllMotion(Entry entry) { SelectItem(new("TrackMotion", entry.Data.Id)); DeleteSelectedItems(); }

        public override void _Input(InputEvent input)
        {
            if(UpdateTimelineNavigation(input))return;
            if(DragHandOver(input)){GetViewport().SetInputAsHandled();return;}
            if(_marquee&&input is InputEventMouseMotion){UpdateMarquee(((InputEventMouse)MakeInputLocal(input)).Position);GetViewport().SetInputAsHandled();return;}
            if (_dragClip == null && _dragPathEntry == null && !_dragKey && !_scrubbing&&!_marquee) return;
            if (input is InputEventMouseMotion)
            {
                UpdatePointer(((InputEventMouse)MakeInputLocal(input)).Position.X);
                GetViewport().SetInputAsHandled();
            }
            else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
            {
                EndDrag(); GetViewport().SetInputAsHandled();
            }
        }

        private void EndDrag()
        {
            EndSelectedKeyDrag();
            _marquee=false;QueueRedraw();
            _dragClip = null; _dragEntry = null; _dragPathEntry = null;
            _dragKeyEntry = null; _dragKeyCamera = null; _dragKey = false; _dragPoseKey=false;
            _scrubbing = false; _hasDragged = false;
        }

        private bool BeginMutation(float x)
        {
            if (!_hasDragged && Math.Abs(x - _dragX) < 3) return false;
            if (!_hasDragged) { App.PushUndo(); _hasDragged = true; }
            return true;
        }

        private void UpdatePointer(float x)
        {
            if(UpdateSelectedKeyDrag(x))return;
            if (_dragKey)
            {
                if (!BeginMutation(x)) return;
                double time = Snap(_keyOriginalTime + (x - _dragX) / TrackWidth * ViewDuration);
                if (Math.Abs(time - _lastKeyTime) < KeyTolerance) return;
                if(_dragPoseKey&&_dragKeyEntry!=null)App.RetimePoseCorrection(_dragKeyEntry,_dragKeyChannel,_lastKeyTime,time);
                else App.RetimeTransform(_dragKeyEntry, _dragKeyCamera, _dragKeyChannel, _lastKeyTime, time);
                _lastKeyTime = time; _selectedKeyTime = time;
                SelectTimelineKey(new TrackRow(_dragPoseKey?"Pose":"Transform","",_dragKeyEntry,_dragKeyCamera,_dragKeyChannel),time,false);
                App.SelectKeyInterpolation(_dragPoseKey?"Pose":"Transform",_dragKeyEntry,_dragKeyCamera,_dragKeyChannel,time);
                App.SetTime(time); QueueRedraw();
            }
            else if (_dragPathEntry != null)
            {
                if (!BeginMutation(x)) return;
                App.SetPathKeyTime(_dragPathEntry, _dragPathIndex,
                    _pathKeyStart + (x - _dragX) / TrackWidth * ViewDuration, false);
            }
            else if (_dragClip != null && _dragEntry != null)
            {
                if (!BeginMutation(x)) return;
                _dragClip.IsPlaceholder=false;if(_clipPropertySnapshot!=null)_dragClip.PropertyAnimation=CloneAnimationState(_clipPropertySnapshot);double change = (x - _dragX) / TrackWidth * ViewDuration;
                if (_clipDrag==ClipDrag.In)
                {
                    double minimum=Math.Min(1.0/App._fps,_length),outPoint=_start+_length;
                    double low=EarliestMotionTrimStart(_dragClip,_start,_offset);
                    if(_start+change<_start&&_dragClip.PropertyAnimation.Channels.TryGetValue("SourceOffset",out var remap)&&PropertyCurveRuntime.HasKeys(remap))App.Status("Animated Source IN: earlier extension is locked to preserve the time remap. Edit Source IN keys to reveal earlier footage.");
                    double start=Math.Clamp(Snap(_start+change),low,Math.Max(low,outPoint-minimum));
                    _dragClip.Start=start;_dragClip.Duration=outPoint-start;
                    double sourceShift=PropertyCurveRuntime.Integrate(_dragClip.PropertyAnimation.Channels.GetValueOrDefault("Speed"),_start,start,_dragClip.Speed,0,double.PositiveInfinity);
                    _dragClip.SourceOffset=Math.Max(0,_offset+sourceShift);
                    if(_dragClip.PropertyAnimation.Channels.TryGetValue("SourceOffset",out var offsetCurve))foreach(var key in offsetCurve.Keys)key.Value=Math.Max(0,key.Value+sourceShift);
                    UpdateClipBlend(_dragEntry,_dragClip,true);
                }
                else if (_clipDrag==ClipDrag.Out)
                {
                    _dragClip.Duration = Math.Clamp(Snap(_length + change), 1.0 / App._fps,
                        Math.Max(1.0 / App._fps, App._duration - _dragClip.Start));
                    UpdateClipBlend(_dragEntry,_dragClip,true);
                }
                else
                {
                    _dragClip.Start = Math.Clamp(Snap(_start + change), 0, Math.Max(0, App._duration - _dragClip.Duration));
                    ShiftMotionPropertyKeys(_dragClip,_dragClip.Start-_start);
                    UpdateClipBlend(_dragEntry,_dragClip);
                }
                // Clip scheduling updates both its source base and authored
                // parameter curves. Do not reinterpret that edit as an inspector
                // value change and insert a second key at the playhead.
                try { App.RebuildTrack(_dragEntry); App._propertyEditBefore=null; App.SetTime(App._time); App.RefreshSequenceInspector(); }
                catch (Exception ex) { App.Status(ex.Message); }
            }
            else if (_scrubbing)
            {
                double t = Snap(Seconds(x));
                if (Input.IsPhysicalKeyPressed(Key.Shift))
                {
                    double best = double.NaN; float bestPx = 12f;
                    void Consider(double kt) { float d = Math.Abs(X(kt) - x); if (d < bestPx) { bestPx = d; best = kt; } }
                    foreach (var row in Rows)
                    {
                        if (row.Kind is "Transform" or "Pose")
                        {
                            foreach (double kt in KeyTimes(row)) Consider(kt);
                            foreach (double kt in Schema14KeyTimes(row)) Consider(kt);
                        }
                        else if (row.Kind == "Motion" && row.Object != null)
                        {
                            foreach (var clip in row.Object.Data.MotionClips) { Consider(clip.Start); Consider(clip.Start + clip.Duration); }
                        }
                    }
                    if (App._workArea.Enabled) { Consider(App._workArea.Start); Consider(App._workArea.End); }
                    if (!double.IsNaN(best)) t = Math.Clamp(best, 0, App._duration);
                }
                App.SetTime(t);
            }
        }

        private void UpdateClipBlend(Entry entry,MotionClipData clip,bool retainFade=false)
        {
            var previous=entry.Data.MotionClips.Where(c=>c!=clip&&c.Start<=clip.Start).OrderBy(c=>c.Start).LastOrDefault();
            double overlap=previous==null?0:Math.Max(0,Math.Min(clip.Duration,previous.Start+previous.Duration-clip.Start));
            clip.BlendIn=retainFade?Math.Min(_clipBlendSnapshot.GetValueOrDefault(clip.Id,clip.BlendIn),overlap):overlap;
            // Trimming the outgoing end also changes the following overlap.
            var next=entry.Data.MotionClips.Where(c=>c!=clip&&c.Start>=clip.Start).OrderBy(c=>c.Start).FirstOrDefault();
            if(next!=null)next.BlendIn=Math.Max(0,Math.Min(_clipBlendSnapshot.GetValueOrDefault(next.Id,next.BlendIn),Math.Min(next.Duration,clip.Start+clip.Duration-next.Start)));
        }

        internal Rect2 MotionClipRect(string entryId,string clipId)
        {
            var rows=Rows;int row=rows.FindIndex(r=>r.Kind=="Motion"&&r.Object?.Data.Id==entryId);
            var clip=rows.ElementAtOrDefault(row)?.Object?.Data.MotionClips.FirstOrDefault(c=>c.Id==clipId);
            return clip==null?new Rect2():new Rect2(X(clip.Start),Top+row*RowHeight+2,Math.Max(2,X(clip.Start+clip.Duration)-X(clip.Start)),19);
        }

        private MotionClipData? SelectedClipEdge(Entry entry,float x)
        {
            if(_selectedItem is not{Kind:"MotionClip"} item||item.Target!=entry.Data.Id)return null;
            var selected=entry.Data.MotionClips.FirstOrDefault(c=>c.Id==App._selectedClipId);
            return selected!=null&&x>=X(selected.Start)&&x<=X(selected.Start+selected.Duration)&&Math.Min(x-X(selected.Start),X(selected.Start+selected.Duration)-x)<8?selected:null;
        }

        public override string _GetTooltip(Vector2 atPosition)
        {
            int index=(int)Math.Floor((atPosition.Y-Top)/RowHeight);var rows=Rows;
            if(index<0||index>=rows.Count)return TooltipText;
            if(rows[index].Kind=="Pose")return "Pose corrections are added above motion. Expand to see keyed joints. Drag a diamond to retime it; right-click removes it. Double-click to add a key.";
            if(rows[index].Kind!="Motion")return TooltipText;
            var entry=rows[index].Object!;var clip=SelectedClipEdge(entry,atPosition.X)??entry.Data.MotionClips.OrderByDescending(c=>c.Start).FirstOrDefault(c=>atPosition.X>=X(c.Start)&&atPosition.X<=X(c.Start+c.Duration));
            if(clip==null)return TooltipText;
            float left=atPosition.X-X(clip.Start),right=X(clip.Start+clip.Duration)-atPosition.X;
            double sourceLength=App.MotionSourceLength(entry,clip);
            string action=left<8&&left<=right?"Trim IN · drag to choose a later or earlier source start":right<8?"Trim OUT · drag to change the clip end":"Drag to move this clip";
            double sourceIn=MotionClipClock.SourceTime(clip.PropertyAnimation,clip.Start,clip.Start,clip.Duration,clip.SourceOffset,clip.Speed),sourceOut=MotionClipClock.SourceTime(clip.PropertyAnimation,clip.Start+clip.Duration,clip.Start,clip.Duration,clip.SourceOffset,clip.Speed);
            return $"{clip.Name}\nRecorded source: {sourceLength:0.###} s · grey = unused source · color = active clip\n{(clip.Loop?"Loop source is enabled; repeat marks do not represent additional captured data.":"Past the source end, the last frame holds.")}\n{(clip.PropertyAnimation.Channels.Count>0?"With animated source time, grey tails project the boundary rate; source duration remains the actual recording length. Paused boundaries have no finite tail projection.":"")}\n{action}\nRight-click for Duplicate / Copy / Paste / Delete\nTimeline {clip.Start:0.###}–{clip.Start+clip.Duration:0.###} s\nSource IN {sourceIn:0.###} s · OUT {sourceOut:0.###} s";
        }

        private TransformAnimationData Animation(TrackRow row) => row.Camera?.Animation ?? row.Object!.Data.TransformAnimation;
        private double[] KeyTimes(TrackRow row)
        {
            if(row.Kind=="Pose")return App.PoseCorrectionTimes(row.Object!,row.Channel).Where(t=>double.IsFinite(t)&&t>=0&&t<=App._duration).Distinct().OrderBy(t=>t).ToArray();
            TransformAnimationData animation = Animation(row);
            IEnumerable<double> times = row.Channel switch
            {
                "Position" => animation.Position.Select(k => k.Time),
                "Rotation" => animation.Rotation.Select(k => k.Time),
                "Scale" => animation.Scale.Select(k => k.Time),
                "Lens" => row.Camera?.LensKeys.Select(k => k.Time) ?? Array.Empty<double>(),
                _ => animation.Position.Concat(animation.Rotation).Concat(animation.Scale).Select(k => k.Time)
                    .Concat(row.Camera?.LensKeys.Select(k => k.Time) ?? Array.Empty<double>())
            };
            return times.Where(t => double.IsFinite(t) && t >= 0 && t <= App._duration)
                .Distinct().OrderBy(t => t).ToArray();
        }

        private double[] Schema14KeyTimes(TrackRow row)
        {
            var props=row.Camera?.PropertyAnimation??row.Object?.Data.PropertyAnimation;
            if(props?.Channels==null||props.Channels.Count==0)return Array.Empty<double>();
            IEnumerable<ScalarAnimationCurve> curves=row.Kind=="Pose"
                ?props.Channels.Where(c=>AnimationChannelPolicy.IsPosePath(c.Key,row.Channel)).Select(c=>c.Value)
                :props.Channels.Where(c=>row.Channel=="All"?AnimationChannelPolicy.IsTransformPath(c.Key,"All")||AnimationChannelPolicy.IsGeneralPropertyPath(c.Key):AnimationChannelPolicy.IsTransformPath(c.Key,row.Channel)).Select(c=>c.Value);
            return curves.SelectMany(c=>c.Keys).Select(k=>k.Time).Where(t=>double.IsFinite(t)&&t>=0&&t<=App._duration).Distinct().OrderBy(t=>t).ToArray();
        }
        private bool Selected(TrackRow row) => row.Object != null
            ? App._selected == row.Object
            : row.Camera?.Rig == App._shot && App._selected == null;

        private static string Fit(string text, float pixels, float average = 6.2f)
        {
            int chars = Math.Max(0, (int)(pixels / average));
            return text.Length <= chars ? text : chars > 2 ? text[..(chars - 1)] + "…" : "";
        }

        private void Diamond(float x, float y, Color color, float radius = 4.5f)
            => DrawColoredPolygon(new[] { new Vector2(x, y - radius - 1), new Vector2(x + radius, y),
                new Vector2(x, y + radius + 1), new Vector2(x - radius, y) }, color);

        public override void _Draw()
        {
            if (App == null || App._shot == null) return;
            var rows = Rows; var font = ThemeDB.FallbackFont;
            float end = MotionOnly ? Size.Y : Top + rows.Count * RowHeight;
            if (!MotionOnly) foreach (var (time, _) in App.TimeMarks(TrackWidth)) DrawLine(new Vector2(X(time), 0), new Vector2(X(time), end), App._line);
            if(ViewEnd>App._duration+.01){float endX=X(App._duration);DrawLine(new(endX,Top),new(endX,end),new Color("b89b6d"));DrawString(font,new(endX+4,Top+13),"Shot end",fontSize:9,modulate:new Color("b89b6d"));}
            if(App._workArea.Enabled)
            {
                float inX=Math.Clamp(X(App._workArea.Start),Left,Left+TrackWidth);
                float outX=Math.Clamp(X(App._workArea.End),Left,Left+TrackWidth);
                if(inX>Left)DrawRect(new Rect2(Left,Top,inX-Left,Math.Max(0,end-Top)),new Color(0,0,0,.22f));
                if(outX<Left+TrackWidth)DrawRect(new Rect2(outX,Top,Left+TrackWidth-outX,Math.Max(0,end-Top)),new Color(0,0,0,.22f));
                if(X(App._workArea.Start)>=Left&&X(App._workArea.Start)<=Left+TrackWidth)DrawLine(new Vector2(inX,Top-4),new Vector2(inX,end),new Color("e3b963"),1.2f);
                if(X(App._workArea.End)>=Left&&X(App._workArea.End)<=Left+TrackWidth)DrawLine(new Vector2(outX,Top-4),new Vector2(outX,end),new Color("e3b963"),1.2f);
            }
            var visible = MotionOnly ? App._animationDope!.VisibleRows() : (First: 0, Last: rows.Count);
            for (int index = visible.First; index < Math.Min(rows.Count, visible.Last); index++)
            {
                TrackRow row = rows[index]; float y = Top + index * RowHeight; if (row.Kind == "None") continue;
                bool selected = Selected(row);
                if (MotionOnly) { DrawLane(row, y, selected); App._animationDope!.DrawSummaryKeys(this, index); continue; }
                Color text = row.Kind is "Pose" or "HandOver" ? new Color("dec99b") : row.Kind == "Path" ? new Color("9ed8df") : row.Child ? App._muted : App._text;
                DrawRect(new Rect2(0, y, Left - 3, RowHeight - 1), selected ? new Color("30293c") : new Color("1b1b20"));
                if(_selectedItem is {} track&&track.Kind=="Track"+row.Kind&&track.Target==(row.Camera?.Id??row.Object?.Data.Id)&&track.Channel==row.Channel)DrawRect(new Rect2(1,y+1,Left-5,RowHeight-3),App._accent,false,1);
                float labelX = row.Child ? 29 : row.Kind is "Transform" or "Pose" ? 24 : 8;
                if ((row.Kind is "Transform" or "Pose") && !row.Child)
                {
                    bool expanded = _expanded.Contains(row.Target);
                    Vector2[] arrow = expanded
                        ? new[] { new Vector2(8, y + 8), new Vector2(16, y + 8), new Vector2(12, y + 13) }
                        : new[] { new Vector2(9, y + 6), new Vector2(9, y + 14), new Vector2(15, y + 10) };
                    DrawColoredPolygon(arrow, App._muted);
                }
                DrawString(font, new Vector2(labelX, y + 16), Fit(row.Label, Left - labelX - 7), fontSize: 11, modulate: text);
                if(row.Kind=="HandOver")DrawHandOverRow(row.Object!,y);
                else if(row.Kind=="Pose")DrawPoseCorrectionRow(row,y,selected);
                else if (row.Kind == "Transform") DrawTransformRow(row, y, selected);
                else if (row.Kind == "Path") DrawPathRow(row.Object!, y, selected);
                else DrawMotionRow(row.Object!, y, selected);
            }
            float head = X(App._time);
            if(head>=Left&&head<=Left+TrackWidth)
                DrawLine(new Vector2(head, 0), new Vector2(head, Math.Max(end, Size.Y)), new Color("f2ecff"), 1.5f);
            DrawMarquee();
        }

        void DrawLane(TrackRow row, float y, bool selected)
        {
            if (row.Kind == "Motion") DrawMotionRow(row.Object!, y, selected);
            else if (row.Kind == "Path") DrawPathRow(row.Object!, y, selected);
            else if (row.Kind == "HandOver") DrawHandOverRow(row.Object!, y);
            else DrawCameraMove(row, y);
        }
        void DrawCameraMove(TrackRow row, float y)
        {
            if(row.Camera is {} moving&&!row.Child&&App.CameraMovementActive(moving)&&moving.Movement.Start<ViewEnd&&moving.Movement.Start+moving.Movement.Duration>ViewStart)
            {
                var movement=moving.Movement;float from=X(Math.Max(ViewStart,movement.Start)),to=X(Math.Min(ViewEnd,movement.Start+movement.Duration));DrawRect(new Rect2(from,y+2,Math.Max(2,to-from),19),new Color("38565d"));
                DrawString(ThemeDB.FallbackFont,new Vector2(from+6,y+16),Fit((MotionOnly?"Camera move · ":"")+movement.Mode+(movement.Mode=="Orbit"?" · "+movement.OrbitDegrees.ToString("0.#")+"°":""),to-from-12),fontSize:11,modulate:new Color("bde5ec"));
                if(_selectedItem is {} item&&item.Target==moving.Id&&(item.Kind=="CameraMove"||item.Kind=="TrackTransform"&&item.Channel=="All"))DrawRect(new Rect2(from,y+2,Math.Max(2,to-from),19),new Color("bde5ec"),false,1.5f);
            }
        }

        private void DrawTransformRow(TrackRow row, float y, bool selected)
        {
            DrawRect(new Rect2(Left, y + 2, TrackWidth, RowHeight - 5), row.Child ? new Color("202027") : new Color("28232f"));
            DrawCameraMove(row, y);
            double[] times = KeyTimes(row);
            foreach (double time in times.Where(t=>t>=ViewStart&&t<=ViewEnd))
            {
                bool chosen = IsTimelineKeySelected(row,time);
                Diamond(X(time), y + 11, chosen ? new Color("f0e6ff") : selected ? App._accent : new Color("897c9b"));
            }
            double[] propTimes = Schema14KeyTimes(row);
            foreach (double time in propTimes.Where(t=>t>=ViewStart&&t<=ViewEnd&&!times.Any(l=>Math.Abs(l-t)<.0001)))
                Diamond(X(time), y + 11, selected ? new Color("8ed0a3") : new Color("5f9273"), 3.6f);
            if (times.Length == 0 && propTimes.Length == 0 && row.Child)
                DrawString(ThemeDB.FallbackFont, new Vector2(Left + 7, y + 16), "Double-click to add key", fontSize: 11, modulate: new Color("77727e"));
        }

        private void DrawPoseCorrectionRow(TrackRow row,float y,bool selected)
        {
            DrawRect(new Rect2(Left,y+2,TrackWidth,RowHeight-5),row.Child?new Color("28251f"):new Color("302a21"));
            var times=KeyTimes(row);
            foreach(double time in times.Where(t=>t>=ViewStart&&t<=ViewEnd))
            {
                bool chosen=IsTimelineKeySelected(row,time);
                Diamond(X(time),y+11,chosen?new Color("fff0cd"):selected?new Color("e7c787"):new Color("b49b70"));
            }
            if(times.Length==0&&!row.Child)DrawString(ThemeDB.FallbackFont,new Vector2(Left+7,y+16),"Double-click to key the selected joint",fontSize:11,modulate:new Color("9d8f76"));
        }

        private void DrawMotionRow(Entry actor, float y, bool selected)
        {
            var font = ThemeDB.FallbackFont;
            var clips = actor.Data.MotionClips.OrderBy(c => c.Start).ToList();
            if (clips.Count == 0 && actor.Player != null)
            {
                DrawRect(new Rect2(Left, y + 2, TrackWidth, 19), new Color("3c3548"));
                DrawString(font, new Vector2(Left + 7, y + 16), Fit(actor.Animation, TrackWidth - 14), fontSize: 11, modulate: App._text); return;
            }
            DrawMotionSourceHandles(actor,clips,y);
            foreach (MotionClipData clip in clips.Where(c => c.Start < ViewEnd && c.Start+c.Duration > ViewStart))
            {
                float start = X(Math.Max(ViewStart,clip.Start)), finish = X(Math.Min(ViewEnd, clip.Start + clip.Duration));
                bool chosen = _selectedItem is {} item&&item.Target==actor.Data.Id&&(item.Kind=="TrackMotion"||item.Kind=="MotionClip"&&item.Id==clip.Id);
                var rect = new Rect2(start, y + 2, Math.Max(2, finish - start), 19);
                DrawRect(rect, chosen ? new Color("67507f") : new Color("43364f"));
                if (chosen) DrawRect(rect, App._accent, false, 1);
                var previous = clips.Where(c => c != clip && c.Start <= clip.Start).LastOrDefault();
                double overlap = previous == null ? 0 : Math.Min(clip.BlendIn, previous.Start + previous.Duration - clip.Start);
                if (overlap > 0&&clip.Start+overlap>ViewStart)
                {
                    float blendEnd = Math.Min(finish, X(clip.Start + overlap));
                    DrawRect(new Rect2(start, y + 2, blendEnd - start, 19), new Color("8a72a6"));
                    DrawLine(new Vector2(start, y + 20), new Vector2(blendEnd, y + 3), new Color("c6afe5"));
                }
                DrawMotionSourceStatus(actor,clip,rect,y);
                DrawLine(new Vector2(start + 3, y + 5), new Vector2(start + 3, y + 18), new Color("d3c2df"), 2);
                DrawLine(new Vector2(finish - 3, y + 5), new Vector2(finish - 3, y + 18), new Color("d3c2df"), 2);
                DrawString(font, new Vector2(start + 9, y + 16), MotionOnly?Fit(clip.Name+(clip.Loop?" ↻":""),rect.Size.X-24):Fit(clip.Name+(clip.Loop?" ↻":"")+" · source "+App.MotionSourceLength(actor,clip).ToString("0.##")+" s"+(clip.SourceOffset>1.0/App._fps?$" · IN {clip.SourceOffset:0.##} s":""), rect.Size.X - 24), fontSize: 11, modulate: App._text);
            }
            // Selected trim handles remain visible and reachable when an
            // overlapping incoming clip is drawn above the outgoing clip.
            var selectedClip=_selectedItem is {Kind:"MotionClip"} chosenClip&&chosenClip.Target==actor.Data.Id?clips.FirstOrDefault(c=>c.Id==chosenClip.Id):null;
            if(selectedClip!=null&&selectedClip.Start<ViewEnd&&selectedClip.Start+selectedClip.Duration>ViewStart)
            {
                float begin=X(Math.Max(ViewStart,selectedClip.Start)),end=X(Math.Min(ViewEnd,selectedClip.Start+selectedClip.Duration));
                DrawRect(new Rect2(begin,y+2,Math.Max(2,end-begin),19),App._accent,false,1);
                DrawLine(new Vector2(begin+3,y+5),new Vector2(begin+3,y+18),new Color("f0e0ff"),2);
                DrawLine(new Vector2(end-3,y+5),new Vector2(end-3,y+18),new Color("f0e0ff"),2);
            }
        }

        private void DrawPathRow(Entry actor, float y, bool selected)
        {
            double[] times = ActorPathRuntime.PointTimes(actor.Data.Path);
            if (times.Length > 0)
            {
                double start=Math.Max(ViewStart,actor.Data.Path.Start+times[0]),end=Math.Min(ViewEnd,actor.Data.Path.Start+times[^1]);
                if(end>=start){float begin=X(start),finish=X(end);DrawRect(MotionOnly?new Rect2(begin,y+2,Math.Max(2,finish-begin),19):new Rect2(begin,y+9,Math.Max(2,finish-begin),4),new Color(MotionOnly?actor.Data.Path.Enabled?"2b545d":"2e3a3d":"3b6570"));if(MotionOnly&&_selectedItem is{Kind:"TrackPath"} chosen&&chosen.Target==actor.Data.Id)DrawRect(new Rect2(begin,y+2,Math.Max(2,finish-begin),19),new Color("bde5ec"),false,1.5f);}
            }
            for (int i = 0; i < times.Length; i++)
            {
                double absoluteTime = actor.Data.Path.Start + times[i];
                if (absoluteTime < ViewStart || absoluteTime > ViewEnd) continue;
                float x = X(absoluteTime);
                Color color = actor.Data.Path.Enabled ? selected && i == App._selectedPathPoint
                    ? new Color("c2f5fc") : new Color("78c4d1") : new Color("62757a");
                Diamond(x, y + 11, IsTimelineKeySelected(new TrackRow("Path","",Object:actor),absoluteTime)?new Color("ffdc62"):color);
                if (!MotionOnly && times.Length < 12) DrawString(ThemeDB.FallbackFont, new Vector2(Math.Min(x + 7, Size.X - 24), y + 16), "P" + (i + 1), fontSize: 11, modulate: App._text);
            }
        }

        public override void _GuiInput(InputEvent input)
        {
            bool pressed=App._pressInTimeline;App._pressInTimeline=true;
            try{HandleInput(input);App._animationLastSelected=App._selected?.Data.Id??App._selectedCamera?.Id??"";}finally{App._pressInTimeline=pressed;}
        }
        void SelectCameraMove(CameraEntry camera)
        {App.SelectCamera(camera);App._movementExpanded=true;App.RefreshCameraMovementInspector();SelectItem(new("CameraMove",camera.Id));}
        void HandleInput(InputEvent input)
        {
            if(BeginTimelineNavigation(input))return;
            if(_marquee&&input is InputEventMouseMotion marqueeMotion){UpdateMarquee(marqueeMotion.Position);AcceptEvent();return;}
            if (input is InputEventMouseButton button && button.ButtonIndex is MouseButton.Left or MouseButton.Right)
            {
                if (!button.Pressed) { if (button.ButtonIndex == MouseButton.Left) EndDrag(); return; }
                GrabFocus();
                int index = (int)Math.Floor((button.Position.Y - Top) / RowHeight);
                var rows = Rows;
                if(button.ButtonIndex==MouseButton.Left&&!button.DoubleClick&&button.Position.X>=Left&&button.Position.Y>=Top&&!HitTimelineItem(rows,index,button.Position.X))
                {BeginMarquee(button);AcceptEvent();return;}
                if (index < 0 || index >= rows.Count)
                {
                    if (button.ButtonIndex == MouseButton.Left && button.Position.X >= Left) { _scrubbing = true; App.SetTime(Snap(Seconds(button.Position.X))); AcceptEvent(); }
                    return;
                }
                TrackRow row = rows[index];
                if(row.Kind=="HandOver"){HandOverInput(row.Object!,button);AcceptEvent();return;}
                if(button.ButtonIndex==MouseButton.Right&&button.Position.X<Left){SelectTrack(row);ShowItemMenu(button.Position);AcceptEvent();return;}
                if(row.Kind=="None")return;
                if(row.Kind=="CameraMove"){SelectCameraMove(row.Camera!);if(button.ButtonIndex==MouseButton.Right)ShowItemMenu(button.Position);AcceptEvent();return;}
                if (row.Kind == "Transform") { TransformInput(row, button); return; }
                if(row.Kind=="Pose"){PoseCorrectionInput(row,button);return;}
                Entry actor = row.Object!;
                if (row.Kind == "Path")
                {
                    double[] times = ActorPathRuntime.PointTimes(actor.Data.Path); int point = -1; float nearest = 9;
                    for (int i = 0; i < times.Length; i++) { float d = Math.Abs(button.Position.X - X(actor.Data.Path.Start + times[i])); if (d < nearest) { nearest = d; point = i; } }
                    if (point >= 0 && button.Position.X >= Left - 8)
                    {
                        SelectTimelineKey(row,actor.Data.Path.Start+times[point],button.CtrlPressed||button.ShiftPressed);
                        if(button.ButtonIndex==MouseButton.Right){DeleteSelectedKeys();AcceptEvent();return;}
                        if(!BeginSelectedKeyDrag(row,actor.Data.Path.Start+times[point],button.Position.X)){AcceptEvent();return;}
                        App.SelectPathKey(actor, point); _dragPathEntry = actor; _dragPathIndex = point; _dragX = button.Position.X;
                        _pathKeyStart = actor.Data.Path.Start + times[point]; _hasDragged = false; AcceptEvent(); return;
                    }
                    if(button.Position.X>=Left&&HitPathSpan(row,button.Position.X)){SelectTrack(row);if(button.ButtonIndex==MouseButton.Right)ShowItemMenu(button.Position);AcceptEvent();return;}
                    if(button.ButtonIndex!=MouseButton.Left)return;App.Select(actor); App.ShowInspectorSection("Path");if(button.Position.X<Left)SelectTrack(row);
                    if (button.Position.X >= Left) { _scrubbing = true; App.SetTime(Snap(Seconds(button.Position.X))); }
                    AcceptEvent(); return;
                }
                if (button.Position.X < Left) { SelectTrack(row); AcceptEvent(); return; }
                var clip = SelectedClipEdge(actor,button.Position.X)??actor.Data.MotionClips.OrderByDescending(c => c.Start)
                    .FirstOrDefault(c => button.Position.X >= X(c.Start) && button.Position.X <= X(c.Start + c.Duration));
                if (clip != null)
                {
                    App.SetPlaying(false);SelectMotionClip(actor,clip);
                    if(button.ButtonIndex==MouseButton.Right){ShowItemMenu(button.Position);AcceptEvent();return;}
                    _hasDragged = false; _dragEntry = actor; _dragClip = clip; _dragX = button.Position.X;
                    _start = clip.Start; _length = clip.Duration; _offset=clip.SourceOffset;_clipPropertySnapshot=CloneAnimationState(clip.PropertyAnimation);
                    _clipBlendSnapshot.Clear();foreach(var source in actor.Data.MotionClips)_clipBlendSnapshot[source.Id]=source.BlendIn;
                    float fromStart=button.Position.X-X(clip.Start),fromEnd=X(clip.Start+clip.Duration)-button.Position.X;
                    _clipDrag=fromStart<8&&fromStart<=fromEnd?ClipDrag.In:fromEnd<8?ClipDrag.Out:ClipDrag.Move;
                    AcceptEvent(); return;
                }
                if(actor.NativeTrack==null&&actor.Player!=null&&actor.Animation!=""){SelectTrack(row);if(button.ButtonIndex==MouseButton.Right)ShowItemMenu(button.Position);AcceptEvent();return;}
                if(button.ButtonIndex==MouseButton.Right){SelectTrack(row);ShowItemMenu(button.Position);AcceptEvent();return;}
                if(button.ButtonIndex==MouseButton.Left){ClearKeySelection();_scrubbing = true; App.SetTime(Snap(Seconds(button.Position.X))); AcceptEvent();}
            }
            else if (input is InputEventMouseMotion motion && (_dragClip != null || _dragPathEntry != null || _dragKey || _scrubbing))
            { UpdatePointer(motion.Position.X); AcceptEvent(); }
            else if (input is InputEventMouseMotion over && !App.AnimationNavigationSpaceHeld)
            {
                int index = (int)Math.Floor((over.Position.Y - Top) / RowHeight); var rows = Rows; var clips = index >= 0 && index < rows.Count && rows[index].Kind == "Motion" ? rows[index].Object!.Data.MotionClips : null;
                MouseDefaultCursorShape = over.Position.X >= Left && clips?.Any(c => Math.Abs(X(c.Start) - over.Position.X) < 8 || Math.Abs(X(c.Start + c.Duration) - over.Position.X) < 8) == true ? CursorShape.Hsize : CursorShape.Arrow;
            }
        }

        private void PoseCorrectionInput(TrackRow row,InputEventMouseButton button)
        {
            if(button.Position.X<Left)
            {
                if(button.ButtonIndex==MouseButton.Left)
                {
                    if(!row.Child&&button.Position.X<25){if(!_expanded.Add(row.Target))_expanded.Remove(row.Target);UpdateMinimumHeight();if(_expanded.Contains(row.Target))ScrollGroupIntoView(row.Target);}
                    App.SelectPoseCorrectionTimeline(row.Object!,row.Channel,App._time);AcceptEvent();
                    if(button.Position.X>=25)SelectTrack(row);
                }
                return;
            }
            double nearest=double.NaN;float distance=8;
            foreach(double time in KeyTimes(row)){float d=Math.Abs(button.Position.X-X(time));if(d<distance){nearest=time;distance=d;}}
            if(double.IsFinite(nearest))
            {
                if(button.ButtonIndex==MouseButton.Right){SelectTimelineKey(row,nearest,false);DeleteSelectedKeys();AcceptEvent();return;}
                App.SetPlaying(false);App.SelectPoseCorrectionTimeline(row.Object!,row.Channel,nearest);App.SelectKeyInterpolation("Pose",row.Object,null,row.Channel,nearest);
                SelectTimelineKey(row,nearest,button.CtrlPressed||button.ShiftPressed);
                if(!BeginSelectedKeyDrag(row,nearest,button.Position.X)){AcceptEvent();return;}
                _selectedKeyTarget=row.Target;_selectedKeyChannel=row.Channel;_selectedKeyTime=nearest;
                _dragKey=true;_dragPoseKey=true;_dragKeyEntry=row.Object;_dragKeyCamera=null;_dragKeyChannel=row.Channel;_dragX=button.Position.X;_keyOriginalTime=_lastKeyTime=nearest;_hasDragged=false;AcceptEvent();return;
            }
            if(button.ButtonIndex!=MouseButton.Left)return;
            App.SelectPoseCorrectionTimeline(row.Object!,row.Channel,Snap(Seconds(button.Position.X)));
            if(button.DoubleClick){App.CapturePoseCorrectionKey(row.Channel);App.SelectKeyInterpolation("Pose",row.Object,null,row.Channel,App._time);_selectedKeyTarget=row.Target;_selectedKeyChannel=row.Channel;_selectedKeyTime=App._time;SelectTimelineKey(row,App._time,false);UpdateMinimumHeight();}
            else _scrubbing=true;
            AcceptEvent();QueueRedraw();
        }

        private void TransformInput(TrackRow row, InputEventMouseButton button)
        {
            if (button.Position.X < Left)
            {
                if (button.ButtonIndex == MouseButton.Left)
                {
                    if (!row.Child && button.Position.X < 25)
                    { if (!_expanded.Add(row.Target)) _expanded.Remove(row.Target); UpdateMinimumHeight();if(_expanded.Contains(row.Target))ScrollGroupIntoView(row.Target); }
                    if (row.Camera != null) App.SelectCamera(row.Camera); else App.Select(row.Object);
                    if(button.Position.X>=25)SelectTrack(row);
                    AcceptEvent();
                }
                return;
            }
            double[] times = KeyTimes(row);
            double nearest = double.NaN; float distance = 8;
            foreach (double time in times) { float d = Math.Abs(button.Position.X - X(time)); if (d < distance) { distance = d; nearest = time; } }
            if (double.IsFinite(nearest))
            {
                if (button.ButtonIndex == MouseButton.Right)
                { SelectTimelineKey(row,nearest,false);DeleteSelectedKeys();AcceptEvent(); return; }
                App.SetPlaying(false);
                App.SelectTransformTimeline(row.Object, row.Camera, row.Channel, nearest);
                SelectTimelineKey(row,nearest,button.CtrlPressed||button.ShiftPressed);
                if(!BeginSelectedKeyDrag(row,nearest,button.Position.X)){AcceptEvent();return;}
                _selectedKeyTarget = row.Target; _selectedKeyChannel = row.Channel; _selectedKeyTime = nearest;
                _dragKey = true; _dragPoseKey=false; _dragKeyEntry = row.Object; _dragKeyCamera = row.Camera; _dragKeyChannel = row.Channel;
                _dragX = button.Position.X; _keyOriginalTime = _lastKeyTime = nearest; _hasDragged = false; AcceptEvent(); return;
            }
            if(HitCameraMove(row,button.Position.X))
            {
                SelectCameraMove(row.Camera!);
                if(button.ButtonIndex==MouseButton.Right)ShowItemMenu(button.Position);AcceptEvent();return;
            }
            if (button.ButtonIndex == MouseButton.Right) return;
            if (row.Camera != null) App.SelectCamera(row.Camera); else App.Select(row.Object);
            App.SetTime(Snap(Seconds(button.Position.X)));
            if (button.DoubleClick)
            {
                App.CaptureSelectedTransformKey(row.Channel);
                _selectedKeyTarget = row.Target; _selectedKeyChannel = row.Channel; _selectedKeyTime = App._time;
                SelectTimelineKey(row,App._time,false);
            }
            else _scrubbing = true;
            AcceptEvent(); QueueRedraw();
        }
    }
}
