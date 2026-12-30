using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    string _framingSubjectId="";
    readonly List<(string Id,Button Card)> _cameraStripButtons=new();
    VBoxContainer? _cameraStrip;
    Label? _cameraStripTitle;
    void RefreshCameraStoryboardStrip()
    {
        if(!GodotObject.IsInstanceValid(_cameraStrip))return;
        if(!_cameraStripButtons.Select(item=>item.Id).SequenceEqual(_cameras.Select(cam=>cam.Id)))FillCameraStoryboardStrip();
        foreach(var (id,card) in _cameraStripButtons)
        {
            var cam=_cameras.First(c=>c.Id==id);
            bool active=cam.Rig==_shot;
            card.ButtonPressed=active;
            card.Text=$"{(active?"● ":"○ ")}{cam.Name}  ·  {cam.Rig.FocalLengthMm:0.#} mm";
            card.Icon=UiIcon("camera",active?new Color("c3aeff"):new Color("8a869e"),13);
            card.TooltipText=$"Activate {cam.Name} ({cam.Rig.FocalLengthMm:0.#} mm)";
        }
    }
    void FillCameraStoryboardStrip()
    {
        // Queued for deletion rather than freed: the click that changed the cameras may come from one of these cards.
        foreach(Node child in _cameraStrip!.GetChildren()){_cameraStrip.RemoveChild(child);child.QueueFree();}
        _cameraStripButtons.Clear();_cameraStripTitle!.Text=$"SCENE CAMERAS · {_cameras.Count}";
        foreach(var cam in _cameras)
        {
            string id=cam.Id;
            var card=Button(cam.Name,()=>{if(_cameras.FirstOrDefault(c=>c.Id==id) is {} camera)SelectCamera(camera);RefreshCameraStoryboardStrip();},true);
            card.Alignment=HorizontalAlignment.Left;card.ClipText=true;card.AddThemeFontSizeOverride("font_size",11);
            var pressed=CompactStyle(new Color("322a44"),6,4);pressed.BorderColor=new Color("8973c7");pressed.SetBorderWidthAll(1);
            card.AddThemeStyleboxOverride("normal",CompactStyle(new Color("1e1e25"),6,4));
            card.AddThemeStyleboxOverride("hover",CompactStyle(new Color("2a2835"),6,4));
            card.AddThemeStyleboxOverride("pressed",pressed);
            _cameraStrip.AddChild(card);_cameraStripButtons.Add((id,card));
        }
    }
    void BuildIllustratedCameraLibrary()
    {
        _cameraStripTitle=Text("",10,true);var stripHeader=Row(_cameraStripTitle,Space(),Button("+ New",()=>AddCameraFromView(false)),Button("Dup",()=>AddCameraFromView(true)));
        foreach(var b in stripHeader.GetChildren().OfType<Button>()){b.AddThemeFontSizeOverride("font_size",10);b.AddThemeStyleboxOverride("normal",CompactStyle(new Color("24232b"),5,2));}
        _library.AddChild(stripHeader);
        _cameraStrip=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};_cameraStrip.AddThemeConstantOverride("separation",3);
        FillCameraStoryboardStrip();RefreshCameraStoryboardStrip();
        _library.AddChild(_cameraStrip);
        _library.AddChild(new HSeparator());
        var filter=new OptionButton{FitToLongestItem=false};foreach(string choice in new[]{"All camera presets","Framing","Basic movements","Aerial movements"})filter.AddItem(choice);_library.AddChild(filter);
        var search=new LineEdit{PlaceholderText="Search camera presets…",ClearButtonEnabled=true};_library.AddChild(search);
        var note=Text("Framing uses the selected subject. Movements start at frame 0 from your current composition.",11,true);note.AutowrapMode=TextServer.AutowrapMode.WordSmart;_library.AddChild(note);
        var sections=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};sections.AddThemeConstantOverride("separation",8);_library.AddChild(sections);
        void Populate()
        {
            foreach(Node child in sections.GetChildren()){sections.RemoveChild(child);child.QueueFree();}
            if(filter.Selected is 0 or 1)
            {
                var framings=CameraFramingCatalog.All.Where(p=>search.Text==""||(p.Name+" "+p.Description).Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(framings.Length>0)
                {
                    sections.AddChild(Text("FRAMING · "+framings.Length,11,true));var grid=new GridContainer{Columns=2,SizeFlagsHorizontal=SizeFlags.ExpandFill};sections.AddChild(grid);
                    foreach(var preset in framings){var item=preset;var card=CreateCameraPresetCard(item.Name,"framing:"+item.Id,item.Description);card.Pressed+=()=>{try{ApplyCameraFraming(item.Id);}catch(Exception ex){Error(ex.Message);}};grid.AddChild(card);}
                }
            }
            foreach(string group in new[]{"Basic","Aerial"})
            {
                if(filter.Selected==1||filter.Selected==2&&group!="Basic"||filter.Selected==3&&group!="Aerial")continue;
                var moves=CameraMoveCatalog.All.Where(p=>p.Category==group&&(search.Text==""||(p.Name+" "+p.Description).Contains(search.Text,StringComparison.OrdinalIgnoreCase))).ToArray();if(moves.Length==0)continue;
                sections.AddChild(Text(group.ToUpperInvariant()+" MOVEMENTS · "+moves.Length,11,true));var grid=new GridContainer{Columns=2,SizeFlagsHorizontal=SizeFlags.ExpandFill};sections.AddChild(grid);
                foreach(var preset in moves){var item=preset;var card=CreateCameraPresetCard(item.Name,item.Id,item.Description+"\nApply from frame 0 to "+ActiveCameraName+".");card.Pressed+=()=>{try{ApplyIllustratedCameraMove(item.Id);}catch(Exception ex){Error(ex.Message);}};grid.AddChild(card);}
            }
            if(sections.GetChildCount()==0)sections.AddChild(Text("No matching camera presets.",11,true));
        }
        filter.ItemSelected+=_=>Populate();search.TextChanged+=_=>Populate();Populate();_library.AddChild(Button("Clear camera keys",ClearCameraAnimation));
    }

    Button CreateCameraPresetCard(string name,string diagram,string detail)
    {
        var card=new Button{Text="",CustomMinimumSize=new Vector2(88,106),SizeFlagsHorizontal=SizeFlags.ExpandFill,FocusMode=FocusModeEnum.None,TooltipText=name+"\n"+detail};
        card.AddThemeStyleboxOverride("normal",CompactStyle(new Color("202025"),3,3));card.AddThemeStyleboxOverride("hover",CompactStyle(new Color("302b3a"),3,3));
        var column=new VBoxContainer{MouseFilter=MouseFilterEnum.Ignore};column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);column.OffsetLeft=4;column.OffsetRight=-4;column.OffsetTop=3;column.OffsetBottom=-4;column.AddThemeConstantOverride("separation",2);card.AddChild(column);
        Control illustration=diagram.StartsWith("framing:",StringComparison.Ordinal)?new CameraFramingDiagram{PresetId=diagram[8..]}:new CameraMoveDiagram{PresetId=diagram};
        illustration.CustomMinimumSize=new Vector2(80,68);illustration.SizeFlagsVertical=SizeFlags.ExpandFill;illustration.MouseFilter=MouseFilterEnum.Ignore;illustration.ClipContents=true;column.AddChild(illustration);
        var label=Text(name,11);label.AutowrapMode=TextServer.AutowrapMode.WordSmart;label.MaxLinesVisible=2;label.HorizontalAlignment=HorizontalAlignment.Center;label.CustomMinimumSize=new Vector2(0,28);label.MouseFilter=MouseFilterEnum.Ignore;column.AddChild(label);return card;
    }

    void ApplyCameraFraming(string id)
    {
        var preset=CameraFramingCatalog.Find(id)??throw new System.IO.InvalidDataException("Unknown framing preset: "+id);
        var subject=CameraFramingSubject();var working=_pilot?_shot.ShotCamera.GlobalTransform:_editorCamera.GlobalTransform;
        float fov=_pilot?_shot.ShotCamera.Fov:_editorCamera.Fov;
        if(!_pilot&&_editorCamera.KeepAspect==Camera3D.KeepAspectEnum.Height)
        {
            float aspect=_sceneViewport.Size.X/(float)Math.Max(1,_sceneViewport.Size.Y);fov=Mathf.RadToDeg(2*Mathf.Atan(Mathf.Tan(Mathf.DegToRad(fov)*.5f)*aspect));
        }
        PushUndo();_playing=false;_play.Text="▶";var camera=_cameras.First(c=>c.Rig==_shot);DisableCameraTrackingForPreset(camera);camera.Rig.ClearKeys();CameraFramingCatalog.Apply(camera.Rig,preset.Id,subject,working,fov,ProjectAspect);SyncCameraFromRig(camera);SetTime(_time);SelectCamera(camera);UpdatePreview();
        Status(preset.Name+" framing applied to "+camera.Name+".");
    }
    FramingSubject CameraFramingSubject()
    {
        Entry? entry=_selected;
        if(entry!=null)_framingSubjectId=entry.Data.Id;
        else if(_framingSubjectId!="")entry=_entries.FirstOrDefault(e=>e.Data.Id==_framingSubjectId);
        if(entry==null)
        {
            Vector3 position=_shot.GlobalPosition,forward=-_shot.GlobalBasis.Orthonormalized().Z;
            var candidates=_entries.Where(e=>e.Node is RiggedActor||e.NativeTrack!=null).ToArray();if(candidates.Length==0)candidates=_entries.ToArray();
            entry=candidates.OrderByDescending(e=>{var b=PreparedEntryBounds(e);var delta=e.Node.GlobalTransform*b.GetCenter()-position;return delta.LengthSquared()<.00001f?1:forward.Dot(delta.Normalized());}).FirstOrDefault();
            if(entry!=null)_framingSubjectId=entry.Data.Id;
        }
        if(entry==null)
        {
            Vector3 center=_shot.GlobalPosition-_shot.GlobalBasis.Orthonormalized().Z*6;return new FramingSubject(new Aabb(center-Vector3.One,Vector3.One*2),Vector3.Forward,center+Vector3.Up*.65f,Vector3.Forward,center+new Vector3(-.3f,.45f,0),center+new Vector3(.3f,.45f,0));
        }
        var local=PreparedEntryBounds(entry);bool found=false;Vector3 minimum=Vector3.Zero,maximum=Vector3.Zero;
        for(int i=0;i<8;i++){var point=entry.Node.GlobalTransform*local.GetEndpoint(i);if(!found){minimum=maximum=point;found=true;}else{minimum=minimum.Min(point);maximum=maximum.Max(point);}}
        var bounds=new Aabb(minimum,maximum-minimum);var direction=entry.Node.GlobalBasis*(entry.NativeTrack?.AnimatedForward??Vector3.Forward);direction.Y=0;if(direction.LengthSquared()<.00001f)direction=Vector3.Forward;direction=direction.Normalized();
        var toLeft=Vector3.Up.Cross(direction);var centerBounds=bounds.GetCenter();var head=centerBounds+Vector3.Up*bounds.Size.Y*.3f;var leftShoulder=centerBounds+Vector3.Up*bounds.Size.Y*.15f+toLeft*bounds.Size.X*.25f;var rightShoulder=centerBounds+Vector3.Up*bounds.Size.Y*.15f-toLeft*bounds.Size.X*.25f;
        if(entry.Node is RiggedActor actor)
        {
            var face=actor.CaptureEvaluatedPose();var localForward=new Vector3(face.Forward[0],face.Forward[1],face.Forward[2]);var bodyForward=entry.Node.GlobalBasis*(actor.GetPoseJointGlobalRotation("Hips")*localForward);bodyForward.Y=0;if(bodyForward.LengthSquared()>.00001f)direction=bodyForward.Normalized();
            var headRotation=actor.GetPoseJointGlobalRotation("Head");head=actor.GlobalTransform*(actor.GetPoseJointPosition("Head")+headRotation*new Vector3(0,.087f,0));
            return new FramingSubject(bounds,direction,head,actor.GlobalBasis*(headRotation*localForward),actor.GlobalTransform*actor.GetPoseJointPosition(actor.TrueSides?"LeftUpperArm":"RightUpperArm"),actor.GlobalTransform*actor.GetPoseJointPosition(actor.TrueSides?"RightUpperArm":"LeftUpperArm"),true){Pelvis=actor.GlobalTransform*actor.GetPoseJointPosition("Hips")};
        }
        var nativeSkeleton=Descendants(entry.Node).OfType<Skeleton3D>().FirstOrDefault();
        if(nativeSkeleton!=null)
        {
            int headBone=Enumerable.Range(0,nativeSkeleton.GetBoneCount()).FirstOrDefault(i=>nativeSkeleton.GetBoneName(i).ToString().Contains("head",StringComparison.OrdinalIgnoreCase),-1);
            if(headBone>=0)head=nativeSkeleton.GlobalTransform*nativeSkeleton.GetBoneGlobalPose(headBone).Origin;
        }
        return new FramingSubject(bounds,direction,head,direction,leftShoulder,rightShoulder);
    }

    void ApplyIllustratedCameraMove(string id)
    {
        Vector3 target=CameraMovementTarget();var camera=_cameras.First(c=>c.Rig==_shot);PushUndo();DisableCameraTrackingForPreset(camera);_playing=false;_play.Text="▶";
        if(!TryApplyNativeOrbitPreset(camera,id,target)){camera.Rig.SetMovementPreset(id,_duration,target);SyncCameraFromRig(camera);}SetTime(0);SelectCamera(camera);
        Status(CameraMoveCatalog.Find(id)!.Name+" applied to "+camera.Name+" from frame 0.");
    }
    Vector3 CameraMovementTarget()
    {
        if(_selected is {} selected)
        {
            var bounds=selected.Node is RiggedActor actor?actor.GetPreparedPoseBounds():PropFactory.CalculateBounds(selected.Node);return selected.Node.GlobalTransform*bounds.GetCenter();
        }
        Vector3 from=_shot.GlobalPosition,forward=-_shot.GlobalBasis.Orthonormalized().Z;
        var query=PhysicsRayQueryParameters3D.Create(from+forward*.4f,from+forward*_shot.ShotCamera.Far,1);query.Exclude=new Godot.Collections.Array<Rid>(_cameras.SelectMany(c=>Descendants(c.Rig).OfType<CollisionObject3D>()).Select(c=>c.GetRid()));
        var hit=IntersectSceneRay(query);if(hit.Count>0){var point=hit["position"].AsVector3();if(from.DistanceSquaredTo(point)>.25f)return point;}
        return from+forward*6;
    }

    partial class CameraFramingDiagram:Control
    {
        public string PresetId="front-wide";
        readonly Color _ink=new("d4d2dd"),_muted=new("77727f"),_accent=new("b7a5ee");
        Vector2 P(float x,float y)=>new(x*Size.X/160,y*Size.Y/90);
        void Line(float x,float y,float xx,float yy,Color color,float width=1.5f)=>DrawLine(P(x,y),P(xx,yy),color,width,true);
        void Person(float x,float y,float scale,bool profile=false,bool back=false)
        {
            DrawCircle(P(x,y-18*scale),Math.Max(2,Size.X/160*4*scale),_ink);Line(x,y-13*scale,x,y+3*scale,_ink,3);
            Line(x,y-9*scale,x-(profile?3:7)*scale,y-2*scale,_ink,2);Line(x,y-9*scale,x+7*scale,y-2*scale,_ink,2);Line(x,y+3*scale,x-6*scale,y+13*scale,_ink,2);Line(x,y+3*scale,x+6*scale,y+13*scale,_ink,2);
            if(!back)Line(x+(profile?3:1)*scale,y-18*scale,x+(profile?6:3)*scale,y-18*scale,_accent,1.3f);
        }
        void Camera(float x,float y)
        {DrawRect(new Rect2(P(x-8,y-5),P(15,10)),_ink);DrawColoredPolygon(new[]{P(x+7,y-3),P(x+13,y-7),P(x+13,y+7),P(x+7,y+3)},_accent);}
        void Frame(float x,float y,float width,float height)=>DrawRect(new Rect2(P(x,y),P(width,height)),_muted,false,1);
        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero,Size),new Color("17171c"));
            if(PresetId=="dutch-angle")DrawSetTransform(Size*.5f,Mathf.DegToRad(-15),Vector2.One);
            if(PresetId=="dutch-angle")
            {
                var saved=Size;DrawRect(new Rect2(-saved*.35f,saved*.7f),_muted,false,1);DrawCircle(new Vector2(0,-saved.Y*.20f),saved.X*.04f,_ink);DrawLine(new Vector2(0,-saved.Y*.12f),new Vector2(0,saved.Y*.18f),_ink,4);DrawLine(new Vector2(0,saved.Y*.18f),new Vector2(-saved.X*.08f,saved.Y*.32f),_ink,3);DrawLine(new Vector2(0,saved.Y*.18f),new Vector2(saved.X*.08f,saved.Y*.32f),_ink,3);DrawSetTransform(Vector2.Zero,0,Vector2.One);return;
            }
            Frame(17,9,126,72);
            switch(PresetId)
            {
                case "current-view":Person(80,47,.95f);Line(27,18,39,18,_accent);Line(27,18,27,30,_accent);Line(133,18,121,18,_accent);Line(133,18,133,30,_accent);Line(27,72,39,72,_accent);Line(27,72,27,60,_accent);Line(133,72,121,72,_accent);Line(133,72,133,60,_accent);break;
                case "front-close-up":DrawCircle(P(80,35),Size.X/160*17,_ink);Line(80,51,80,66,_ink,7);Line(80,61,48,77,_ink,9);Line(80,61,112,77,_ink,9);Line(77,34,85,34,_accent,2);break;
                case "front-medium":case "back-medium":DrawCircle(P(80,28),Size.X/160*9,_ink);Line(80,38,80,48,_ink,5);Line(80,46,80,78,_ink,12);Line(80,47,60,66,_ink,5);Line(80,47,100,66,_ink,5);if(PresetId!="back-medium")Line(77,28,83,28,_accent,1.5f);break;
                case "side-follow":Person(80,48,.95f,true);Line(31,73,132,73,_accent,1);Line(120,69,132,73,_accent);Line(120,77,132,73,_accent);break;
                case "side-close":DrawCircle(P(78,28),Size.X/160*10,_ink);Line(85,28,91,28,_accent,2);Line(78,39,78,48,_ink,5);Line(78,46,78,78,_ink,12);Line(79,48,98,68,_ink,5);break;
                case "top-wide":case "birds-eye":
                    bool bird=PresetId=="birds-eye";DrawArc(P(80,46),Size.X/160*(bird?24:18),0,Mathf.Tau,32,_accent,1.2f,true);DrawCircle(P(80,43),Size.X/160*(bird?4:6),_ink);Line(80,48,80,59,_ink,4);Line(80,52,71,55,_ink,2);Line(80,52,89,55,_ink,2);Camera(80,20);Line(80,25,80,33,_muted);if(bird){Frame(26,17,18,10);Frame(114,61,18,10);}break;
                case "high-angle-45":Person(103,59,.9f);Camera(41,25);Line(52,25,93,39,_accent);Line(52,25,126,74,_muted,1);Line(93,39,126,74,_muted,1);break;
                case "low-angle":case "low-wide":Person(102,43,PresetId=="low-wide"?.82f:1.08f);Camera(36,69);Line(47,69,92,18,_accent);Line(47,69,124,62,_muted,1);Line(92,18,124,62,_muted,1);break;
                case "over-shoulder-left":case "over-shoulder-right":
                    bool left=PresetId=="over-shoulder-left";Person(82,42,.75f);float x=left?38:122;DrawCircle(P(x,61),Size.X/160*13,_muted);DrawColoredPolygon(new[]{P(x-24,81),P(x-13,72),P(x+13,72),P(x+24,81)},_muted);Line(x+(!left?-8:8),64,72,44,_accent,1);break;
                default:Person(80,46,.91f);Line(30,74,130,74,_muted,1);break;
            }
        }
    }

    /// <summary>Own vector illustrations: no screenshots or artwork copied from another product.</summary>
    partial class CameraMoveDiagram:Control
    {
        public string PresetId="static";
        readonly Color _ink=new("d4d2dd"),_soft=new("77727f"),_accent=new("b7a5ee"),_background=new("17171c");
        Vector2 P(float x,float y)=>new(x*Size.X/160,y*Size.Y/90);
        Vector2 P(Vector2 value)=>P(value.X,value.Y);
        void Line(Vector2 a,Vector2 b,Color color,float width=1.4f)=>DrawLine(P(a),P(b),color,width,true);
        void Camera(Vector2 at,bool ghost=false)
        {
            var color=ghost?_soft:_ink;var points=new[]{P(at+new Vector2(-9,-5)),P(at+new Vector2(6,-5)),P(at+new Vector2(6,5)),P(at+new Vector2(-9,5))};DrawColoredPolygon(points,color);
            DrawColoredPolygon(new[]{P(at+new Vector2(6,-3)),P(at+new Vector2(12,-6)),P(at+new Vector2(12,6)),P(at+new Vector2(6,3))},color);
        }
        void Person(Vector2 at,float scale=1,bool ghost=false)
        {
            var color=ghost?_soft:_ink;DrawCircle(P(at+new Vector2(0,-18)*scale),Math.Max(2,Size.X/160*4*scale),color);
            Line(at+new Vector2(0,-13)*scale,at+new Vector2(0,3)*scale,color,2.6f);Line(at+new Vector2(0,-9)*scale,at+new Vector2(-7,-2)*scale,color,2);Line(at+new Vector2(0,-9)*scale,at+new Vector2(7,-2)*scale,color,2);
            Line(at+new Vector2(0,3)*scale,at+new Vector2(-6,13)*scale,color,2);Line(at+new Vector2(0,3)*scale,at+new Vector2(6,13)*scale,color,2);
        }
        void Frustum(Vector2 camera,Vector2 top,Vector2 bottom,bool ghost=false)
        {
            var fill=_soft;fill.A=ghost?.08f:.19f;DrawColoredPolygon(new[]{P(camera+new Vector2(8,0)),P(top),P(bottom)},fill);var color=ghost?_soft:_ink;color.A=ghost?.42f:.65f;
            Line(camera+new Vector2(8,0),top,color,.9f);Line(camera+new Vector2(8,0),bottom,color,.9f);Line(top,bottom,color,.9f);
        }
        void Arrow(params Vector2[] points)
        {
            if(points.Length<2)return;for(int i=1;i<points.Length;i++)Line(points[i-1],points[i],_accent,2);
            var direction=(P(points[^1])-P(points[^2])).Normalized();var side=new Vector2(-direction.Y,direction.X);var end=P(points[^1]);DrawColoredPolygon(new[]{end,end-direction*6+side*3,end-direction*6-side*3},_accent);
        }
        void ArcArrow(Vector2 center,Vector2 radius,float from,float to,int steps=24)
        {
            var points=new Vector2[steps+1];for(int i=0;i<=steps;i++){float a=Mathf.Lerp(from,to,i/(float)steps);points[i]=center+new Vector2(Mathf.Cos(a)*radius.X,Mathf.Sin(a)*radius.Y);}Arrow(points);
        }
        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero,Size),_background);Line(new Vector2(12,77),new Vector2(148,77),new Color("302d36"),.8f);
            if(PresetId.StartsWith("frame-",StringComparison.Ordinal)){DrawFraming();return;}
            if(PresetId.Contains("orbit",StringComparison.Ordinal))
            {
                Person(new Vector2(82,44),.78f);Frustum(new Vector2(28,63),new Vector2(78,22),new Vector2(92,66));Camera(new Vector2(28,63));
                bool up=PresetId=="ascending-orbit",down=PresetId=="descending-orbit";Camera(new Vector2(122,up?24:down?69:45),true);ArcArrow(new Vector2(82,56),new Vector2(52,22),Mathf.Pi*.88f,Mathf.Pi*1.88f);
                if(up)Arrow(new Vector2(139,64),new Vector2(139,25));if(down)Arrow(new Vector2(139,24),new Vector2(139,66));return;
            }
            if(PresetId is "pan-left" or "pan-right" or "whip-pan")
            {
                Person(new Vector2(83,36),.7f);var a=new Vector2(74,69);Frustum(a,new Vector2(56,14),new Vector2(115,32));Camera(a);
                bool left=PresetId=="pan-left";ArcArrow(new Vector2(79,65),new Vector2(44,31),left?-.1f:-2.9f,left?-2.9f:-.1f);
                if(PresetId=="whip-pan"){Arrow(new Vector2(112,52),new Vector2(132,52));Arrow(new Vector2(108,61),new Vector2(128,61));}return;
            }
            var camera=new Vector2(34,59);Person(new Vector2(116,48),.9f);Frustum(camera,new Vector2(105,18),new Vector2(134,71));Camera(camera);
            switch(PresetId)
            {
                case "static":
                    DrawRect(new Rect2(P(18,44),P(35,29)),_accent,false,1.2f);break;
                case "tilt-up":case "tilt-down":
                    bool tiltUp=PresetId=="tilt-up";Frustum(camera,new Vector2(116,tiltUp?2:39),new Vector2(141,tiltUp?42:86),true);
                    ArcArrow(new Vector2(55,53),new Vector2(25,30),tiltUp?.6f:-.9f,tiltUp?-1.1f:.9f);break;
                case "crane-up":case "crane-down":
                    bool rise=PresetId=="crane-up";var crane=new Vector2(34,rise?24:77);Camera(crane,true);Frustum(crane,new Vector2(105,18),new Vector2(134,71),true);Arrow(new Vector2(15,rise?65:24),new Vector2(15,rise?24:76));break;
                case "truck-left":case "truck-right":
                    bool right=PresetId=="truck-right";Camera(new Vector2(right?66:17,right?69:43),true);Arrow(new Vector2(right?26:62,80),new Vector2(right?69:16,right?80:63));break;
                case "dolly-in":case "dolly-out":
                    bool inward=PresetId=="dolly-in";Camera(new Vector2(inward?76:18,inward?48:69),true);Arrow(new Vector2(inward?47:82,inward?70:61),new Vector2(inward?88:25,inward?53:78));break;
                case "zoom-in":case "zoom-out":case "crash-zoom":
                    Frustum(camera,new Vector2(112,29),new Vector2(125,61),true);DrawCircle(P(76,27),Size.X/160*10,_background);DrawArc(P(76,27),Size.X/160*10,0,Mathf.Tau,28,_accent,1.7f,true);Line(new Vector2(83,34),new Vector2(90,41),_accent,2);
                    Line(new Vector2(71,27),new Vector2(81,27),_ink,1.6f);if(PresetId!="zoom-out")Line(new Vector2(76,22),new Vector2(76,32),_ink,1.6f);
                    if(PresetId=="crash-zoom"){Arrow(new Vector2(51,21),new Vector2(65,21));Arrow(new Vector2(51,33),new Vector2(65,33));}break;
                case "handheld":
                    Arrow(new Vector2(18,34),new Vector2(23,26),new Vector2(29,36),new Vector2(36,24),new Vector2(43,34),new Vector2(49,27));Camera(new Vector2(30,64),true);break;
                case "slider-reveal":
                    DrawColoredPolygon(new[]{P(72,24),P(86,30),P(86,73),P(72,66)},new Color("4b4654"));Camera(new Vector2(61,74),true);Arrow(new Vector2(19,81),new Vector2(63,81));break;
                case "push-through":
                    Camera(new Vector2(141,34),true);Arrow(new Vector2(46,63),new Vector2(87,50),new Vector2(142,44));break;
                case "aerial-establishing":
                    Camera(new Vector2(20,19),true);Arrow(new Vector2(60,53),new Vector2(24,20));break;
                case "dive":
                    Camera(new Vector2(24,18),true);Arrow(new Vector2(33,21),new Vector2(80,52));break;
                case "pull-away":
                    Camera(new Vector2(15,30),true);Arrow(new Vector2(75,45),new Vector2(17,28));break;
            }
        }
        void DrawFraming()
        {
            var color=_soft;DrawRect(new Rect2(P(19,10),P(122,70)),color,false,1);
            if(PresetId=="frame-close-up")
            {
                DrawCircle(P(80,32),Size.X/160*12,_ink);Line(new Vector2(80,44),new Vector2(80,58),_ink,7);Line(new Vector2(80,53),new Vector2(53,64),_ink,7);Line(new Vector2(80,53),new Vector2(107,64),_ink,7);Line(new Vector2(80,53),new Vector2(80,78),_ink,18);
            }
            else if(PresetId=="frame-medium-shot")Person(new Vector2(80,60),1.4f);
            else if(PresetId=="frame-high-angle"){Person(new Vector2(105,62),.85f);Camera(new Vector2(35,24));Frustum(new Vector2(35,24),new Vector2(89,45),new Vector2(128,76));Arrow(new Vector2(56,25),new Vector2(90,46));}
            else{Person(new Vector2(80,51),PresetId=="frame-wide-shot"?.72f:1);DrawArc(P(80,45),Size.X/160*21,0,Mathf.Tau,32,_accent,1.1f,true);}
        }
    }
}
