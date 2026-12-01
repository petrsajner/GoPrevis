using Godot;
using System;
using System.Linq;
using System.IO;

namespace GoPrevis;

public partial class GoPrevisApp
{
    bool _viewportDropHovering, _viewportDropAccepted;
    Vector2 _viewportDropPos;
    string _viewportDropLabel = "";

    SubViewportContainer CreateSceneViewportContainer()=>new SceneDropViewport{App=this,MouseTarget=true};
    partial class SceneDropViewport:SubViewportContainer
    {
        public GoPrevisApp App=null!;
        Vector2 _lastValidDropPos;
        bool _hasLastValidDropPos;
        Vector2 ResolveDropPos(Vector2 position)
        {
            bool Valid(Vector2 p)=>p.IsFinite()&&p.X>=-4f&&p.X<=Size.X+4f&&p.Y>=-4f&&p.Y<=Size.Y+4f;
            if(Valid(position))return position;
            if(_hasLastValidDropPos&&Valid(_lastValidDropPos))return _lastValidDropPos;
            var local=GetLocalMousePosition();
            if(Valid(local))return local;
            return Size*.5f;
        }
        public override void _Input(InputEvent input)
        {
            if(input is InputEventMouse mouse)
            {
                var local=GetGlobalTransformWithCanvas().AffineInverse()*mouse.Position;
                if(local.IsFinite()&&local.X>=-4f&&local.X<=Size.X+4f&&local.Y>=-4f&&local.Y<=Size.Y+4f)
                {_lastValidDropPos=local;_hasLastValidDropPos=true;}
            }
        }
        public override void _Notification(int what)
        {
            if(what==(int)NotificationDragEnd||what==(int)NotificationMouseExit)
            {_hasLastValidDropPos=false;App.ClearViewportDropFeedback();}
        }
        public override bool _CanDropData(Vector2 position,Variant data)
        {
            if(data.VariantType!=Variant.Type.Dictionary){App.ClearViewportDropFeedback();return false;}
            var d=data.AsGodotDictionary();
            if(!d.ContainsKey("goprevis_type")){App.ClearViewportDropFeedback();return false;}
            position=ResolveDropPos(position);_lastValidDropPos=position;_hasLastValidDropPos=true;
            string type=d["goprevis_type"].AsString();
            string id=d["id"].AsString();
            var vpPos=App.ObjectGizmoToViewport(position);
            bool accepted;
            string label=d.ContainsKey("label")?d["label"].AsString():id;
            if(type=="asset")
            {
                accepted=true;
                label="Drop "+label;
            }
            else if(type=="animation")
            {
                accepted=App.CanDropSavedAnimation(id,vpPos);
                label=accepted?"Apply "+label:"Select matching target";
            }
            else if(type=="pose")
            {
                var pose=App.FindLibraryPose(id);
                var poseTarget=App.PickMotionTarget(vpPos);
                accepted=pose!=null&&(poseTarget==null||App.CompatiblePose(poseTarget,pose));
                label=accepted?(poseTarget!=null?$"Apply {label} to {poseTarget.Data.Name}":$"Drop {label}"):"Incompatible actor";
            }
            else
            {
                var motion=MotionCatalog.Find(id);
                var target=App.PickMotionTarget(vpPos);
                accepted=motion!=null&&(target==null||App.CompatibleMotion(target,motion));
                label=accepted?(target!=null?$"Apply {label} to {target.Data.Name}":$"Drop {label}"):"Incompatible actor";
            }
            App.SetViewportDropFeedback(position,accepted,label);
            return accepted;
        }
        public override void _DropData(Vector2 position,Variant data)
        {
            position=ResolveDropPos(position);
            _hasLastValidDropPos=false;
            App.ClearViewportDropFeedback();
            var d=data.AsGodotDictionary();
            var vpPos=App.ObjectGizmoToViewport(position);
            try
            {
                string type=d["goprevis_type"].AsString();
                string id=d["id"].AsString();
                if(type=="asset")App.DropAsset(id,App.GroundPoint(vpPos));
                else if(type=="animation")App.DropSavedAnimation(id,vpPos);
                else if(type=="pose")App.DropPose(id,App.PickMotionTarget(vpPos),App.GroundPoint(vpPos));
                else App.DropMotion(id,App.PickMotionTarget(vpPos),App.GroundPoint(vpPos));
            }
            catch(Exception ex){App.Error(ex.Message);}
        }
    }
    void SetViewportDropFeedback(Vector2 localPos,bool accepted,string label)
    {
        _viewportDropHovering=true;
        _viewportDropAccepted=accepted;
        _viewportDropPos=localPos;
        _viewportDropLabel=label;
        _objectGizmoOverlay?.QueueRedraw();
    }
    void ClearViewportDropFeedback()
    {
        if(!_viewportDropHovering)return;
        _viewportDropHovering=false;
        _viewportDropLabel="";
        _objectGizmoOverlay?.QueueRedraw();
    }
    static Control CreateLibraryDragPreview(string caption,Texture2D? icon)
    {
        var panel=new PanelContainer{MouseFilter=MouseFilterEnum.Ignore};
        var boxStyle=new StyleBoxFlat
        {
            BgColor=new Color(0.12f,0.12f,0.16f,0.92f),
            BorderColor=new Color("8f7cd4"),
            CornerRadiusTopLeft=6,CornerRadiusTopRight=6,CornerRadiusBottomLeft=6,CornerRadiusBottomRight=6,
            ContentMarginLeft=7,ContentMarginRight=10,ContentMarginTop=5,ContentMarginBottom=5
        };
        boxStyle.SetBorderWidthAll(1);
        panel.AddThemeStyleboxOverride("panel",boxStyle);
        var row=new HBoxContainer{MouseFilter=MouseFilterEnum.Ignore};
        row.AddThemeConstantOverride("separation",7);
        if(icon!=null)
        {
            row.AddChild(new TextureRect
            {
                Texture=icon,
                ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize=new Vector2(32,32),
                MouseFilter=MouseFilterEnum.Ignore
            });
        }
        var label=new Label{Text=caption,MouseFilter=MouseFilterEnum.Ignore};
        label.AddThemeFontSizeOverride("font_size",12);
        label.AddThemeColorOverride("font_color",new Color("f0ecfa"));
        row.AddChild(label);
        panel.AddChild(row);
        return panel;
    }
    partial class LibraryCard:Button
    {
        public string Kind="asset",Id="",Caption="";
        public Texture2D? PreviewIcon;
        public override Variant _GetDragData(Vector2 atPosition)
        {
            string label=Caption==""?Text:Caption;
            SetDragPreview(CreateLibraryDragPreview(label,PreviewIcon));
            return new Godot.Collections.Dictionary{{"goprevis_type",Kind},{"id",Id},{"label",label}};
        }
    }
    Vector3 GroundPoint(Vector2 screen)
    {
        if(!screen.IsFinite())return new Vector3(_orbitTarget.X,SceneGroundHeight,_orbitTarget.Z);
        var origin=_editorCamera.ProjectRayOrigin(screen);var direction=_editorCamera.ProjectRayNormal(screen);
        if(Math.Abs(direction.Y)<.0001f)return new Vector3(_orbitTarget.X,SceneGroundHeight,_orbitTarget.Z);
        float distance=(SceneGroundHeight-origin.Y)/direction.Y;
        return distance>0&&distance<=120f?origin+direction*distance:new Vector3(_orbitTarget.X,SceneGroundHeight,_orbitTarget.Z);
    }
    CameraEntry? PickCamera(Vector2 point)
    {
        var start=_editorCamera.ProjectRayOrigin(point);var hit=_world.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(start,start+_editorCamera.ProjectRayNormal(point)*500,1));
        if(hit.Count>0&&hit["collider"].AsGodotObject() is Node n&&n.HasMeta("camera_id")){string id=n.GetMeta("camera_id").AsString();return _cameras.FirstOrDefault(c=>c.Id==id);}return null;
    }
    Entry? PickMotionTarget(Vector2 point)
    {
        var physical=Pick(point);if(physical!=null)return physical;
        // A rig's hands and moving limbs can extend outside its simplified body collider.
        // Motion drops also accept the visible projected rig bounds, avoiding accidental actors.
        return _entries.Where(e=>e.Node is RiggedActor||e.NativeTrack!=null)
            .Where(e=>ProjectedActorBounds(e).Grow(5).HasPoint(point))
            .OrderBy(e=>e.Node.GlobalPosition.DistanceSquaredTo(_editorCamera.GlobalPosition)).FirstOrDefault();
    }
    Rect2 ProjectedActorBounds(Entry entry)
    {
        bool found=false;Vector2 min=Vector2.Zero,max=Vector2.Zero;
        if(entry.NativeTrack!=null&&entry.Data.ActorFamily.StartsWith("animal-common-",StringComparison.Ordinal))
        {var bounds=PreparedEntryBounds(entry);for(int i=0;i<8;i++){var world=entry.Node.GlobalTransform*bounds.GetEndpoint(i);if(_editorCamera.IsPositionBehind(world))continue;var point=_editorCamera.UnprojectPosition(world);if(!found){min=max=point;found=true;}else{min=min.Min(point);max=max.Max(point);}}return found?new Rect2(min,max-min):new Rect2(new Vector2(-100000,-100000),Vector2.Zero);}
        foreach(var mesh in Descendants(entry.Node).OfType<MeshInstance3D>())
        {
            if(mesh.Mesh==null)continue;var bounds=mesh.GetAabb();for(int i=0;i<8;i++){var world=mesh.GlobalTransform*bounds.GetEndpoint(i);if(_editorCamera.IsPositionBehind(world))continue;var p=_editorCamera.UnprojectPosition(world);if(!found){min=max=p;found=true;}else{min=min.Min(p);max=max.Max(p);}}
        }
        return found?new Rect2(min,max-min):new Rect2(new Vector2(-100000,-100000),Vector2.Zero);
    }
    bool CompatibleMotion(Entry entry,LibraryMotion motion)=>motion.ActorFamily=="human"?entry.Node is RiggedActor:entry.Data.ActorFamily==motion.ActorFamily&&entry.Player?.HasAnimation(motion.SourceAnimation??"")==true;
    void DropAsset(string kind,Vector3 position)
    {
        PushUndo();var model=ContentCatalog.Find(kind);Entry entry=model!=null?AddCatalogModel(model,position,true):AddObject(kind,position);Select(entry);SetTime(_time);RecordLibraryUse("asset",kind);Status("Added "+entry.Data.Name+". Press K to key its transform.");
    }
    void DropMotion(string id,Entry? target,Vector3 position)
    {
        var motion=MotionCatalog.Find(id)??throw new InvalidDataException("Unknown library motion.");if(target!=null&&!CompatibleMotion(target,motion)){Status("Choose a matching "+motion.ActorFamily+" actor for this motion.");return;}PushUndo();
        target??=AddCatalogModel(ContentCatalog.ForFamily(motion.ActorFamily).FirstOrDefault()??throw new InvalidDataException("No prepared model matches this motion."),position,false);
        if(target.NativeTrack!=null&&target.Data.MotionClips.Count==1&&target.Data.MotionClips[0].IsPlaceholder)target.Data.MotionClips.Clear();
        string source=motion.ActorFamily=="human"?MotionCatalog.MaterializeSource(motion):target.Data.ModelPath!;
        var previous=target.Data.MotionClips.OrderBy(c=>c.Start).LastOrDefault();double blend=previous==null?0:Math.Min(.3,Math.Min(previous.Duration,motion.Duration)*.25);
        double start=previous==null?_time:Math.Max(0,previous.Start+previous.Duration-blend);
        double duration=target.NativeTrack!=null&&motion.Loop&&previous==null?Math.Max(motion.Duration,Math.Max(3,_duration-start)):motion.Duration;
        var clip=new MotionClipData{MotionPath=source,Name=motion.Name,SourceAnimation=motion.SourceAnimation,SourceScale=motion.SourceScale,SourceOffset=motion.SourceOffset,Duration=duration,Start=start,BlendIn=blend,Loop=motion.Loop};
        target.Data.MotionClips.Add(clip);try{RebuildTrack(target);}catch{target.Data.MotionClips.Remove(clip);throw;}_selectedClipId=clip.Id;target.Data.SourceScale=motion.SourceScale;EnsureDuration(clip.Start+clip.Duration);
        Select(target);ShowInspectorSection("Motion");SetTime(SelectedClip?.Start??_time);RecordLibraryUse("motion",id);Status(motion.Name+" added to "+target.Data.Name+".");
    }
    Entry AddFox(Vector3 position,bool defaultMotion)
    {
        var walk=MotionCatalog.Find("fox-walk")!;var data=new ObjectData{Kind="imported",ActorFamily="fox",Name="Fox",ModelPath=MotionCatalog.MaterializeSource(walk),Position=Array3(position),ModelAnimation=walk.SourceAnimation};
        var entry=ImportModelData(data);entry.Node.Position=position;
        if(defaultMotion){data.MotionClips.Add(new MotionClipData{MotionPath=data.ModelPath,Name="Fox walk",SourceAnimation="Walk",SourceScale=1,Start=0,Duration=_duration,Loop=true,BlendIn=0});RebuildTrack(entry);}
        RefreshObjects();return entry;
    }
    void InitializeNativeClip(Entry entry)
    {
        if(entry.NativeTrack==null||entry.Player==null||entry.Animation==""||entry.Data.MotionClips.Count>0)return;var animation=entry.Player.GetAnimation(entry.Animation);
        entry.Data.MotionClips.Add(new MotionClipData{MotionPath=entry.Data.ModelPath!,SourceAnimation=entry.Animation,Name=entry.Animation,SourceScale=1,Duration=animation.Length/Math.Max(.1,entry.Data.Speed),Speed=entry.Data.Speed,Loop=entry.Data.Loop,BlendIn=0,IsPlaceholder=true});RebuildTrack(entry);
    }
}
