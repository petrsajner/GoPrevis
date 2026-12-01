using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

/// <summary>Transient editor-only world transforms; the scene's animation layers remain authoritative.</summary>
public partial class GoPrevisApp
{
    enum ObjectGizmoOperation { None, Move, ScreenMove, Scale, Rotate }
    enum TransformToolMode { Arrange, Move, Rotate, Scale }
    ObjectGizmoOverlay? _objectGizmoOverlay;
    ObjectGizmoOperation _objectGizmoDrag,_objectGizmoHover;
    TransformToolMode _transformTool=TransformToolMode.Arrange;
    bool _gizmoLocalSpace,_gizmoSnapEnabled;
    int _objectGizmoAxis,_objectGizmoHoverAxis;
    bool _objectGizmoGestureStarted,_objectGizmoAxisValid,_objectGizmoPlaneValid,_objectGizmoRotationValid;
    Node3D? _objectGizmoNode;
    Vector2 _objectGizmoMouse;
    Vector3 _objectGizmoOrigin,_objectGizmoAxisWorld,_objectGizmoPlaneNormal,_objectGizmoPlaneStart,_objectGizmoRotationStart;
    Transform3D _objectGizmoStartWorld,_objectGizmoStartLocal;
    float _objectGizmoLength,_objectGizmoAxisStart,_objectGizmoFine=1;
    string _objectGizmoReadout="";
    static readonly Color[] ObjectGizmoColors={new("ef817d"),new("8ed0a3"),new("84acf4")};
    bool ObjectGizmoDragging=>_objectGizmoDrag!=ObjectGizmoOperation.None;
    Node3D? ObjectGizmoTarget=>_selectedCamera?.Rig??_selected?.Node;
    bool ObjectGizmoAvailable=>!_poseEditing&&!_drawingPath&&ObjectGizmoTarget!=null&&SelectedGroupHasUnlocked;
    bool ObjectGizmoPersistentMode=>_transformTool!=TransformToolMode.Arrange;
    bool ObjectGizmoVisible=>ObjectGizmoAvailable&&(ObjectGizmoPersistentMode||_viewportShift||ObjectGizmoDragging);
    bool ObjectGizmoOverlayVisible=>ObjectGizmoVisible||(HasMultiObjectSelection&&!_poseEditing&&!_drawingPath)||_viewportMarqueeActive||_viewportDropHovering;
    bool ObjectGizmoShowMove=>_viewportShift||_transformTool==TransformToolMode.Move;
    bool ObjectGizmoShowRotate=>_viewportShift||_transformTool==TransformToolMode.Rotate;
    bool ObjectGizmoShowScale=>_viewportShift||_transformTool==TransformToolMode.Scale;
    bool ObjectGizmoSnapActive(bool ctrlPressed)=>_gizmoSnapEnabled?!ctrlPressed:ctrlPressed;

    void BuildObjectGizmoOverlay()
    {
        _objectGizmoOverlay=new ObjectGizmoOverlay{App=this,MouseFilter=MouseFilterEnum.Ignore,ClipContents=true};
        _objectGizmoOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);_sceneContainer.AddChild(_objectGizmoOverlay);
    }
    partial class ObjectGizmoOverlay:Control
    {
        public GoPrevisApp App=null!;
        public override void _Process(double delta){Visible=App.ObjectGizmoOverlayVisible;if(Visible)QueueRedraw();}
        public override void _Draw()=>App.DrawObjectGizmo(this);
    }
    static Vector3 ObjectGizmoAxisVector(int axis)=>axis==0?Vector3.Right:axis==1?Vector3.Up:Vector3.Back;
    Vector2 ObjectGizmoToViewport(Vector2 input)=>input*new Vector2(_sceneViewport.Size.X,_sceneViewport.Size.Y)/new Vector2(Math.Max(1,_sceneContainer.Size.X),Math.Max(1,_sceneContainer.Size.Y));
    Vector2 ObjectGizmoToInput(Vector2 viewport)=>viewport*_sceneContainer.Size/new Vector2(Math.Max(1,_sceneViewport.Size.X),Math.Max(1,_sceneViewport.Size.Y));
    bool ObjectGizmoProject(Vector3 world,out Vector2 point)
    {
        point=Vector2.Zero;if(_editorCamera.IsPositionBehind(world))return false;point=ObjectGizmoToInput(_editorCamera.UnprojectPosition(world));return point.IsFinite();
    }
    float ObjectGizmoWorldLength(Vector3 origin)
    {
        float depth=Math.Max(.05f,-(_editorCamera.GlobalTransform.AffineInverse()*origin).Z);var screen=_editorCamera.UnprojectPosition(origin);
        float length=_editorCamera.ProjectPosition(screen+new Vector2(92*_sceneViewport.Size.X/Math.Max(1,_sceneContainer.Size.X),0),depth).DistanceTo(origin);
        return Math.Clamp(float.IsFinite(length)?length:.5f,.025f,100);
    }
    Vector3 ObjectGizmoScaleAxis(Node3D target,int axis)=>HasMultiObjectSelection?ObjectGizmoActiveAxis(target,axis):(target.GlobalBasis.Orthonormalized()*ObjectGizmoAxisVector(axis)).Normalized();
    Vector3 ObjectGizmoActiveAxis(Node3D target,int axis)=>_gizmoLocalSpace?(target.GlobalBasis.Orthonormalized()*ObjectGizmoAxisVector(axis)).Normalized():ObjectGizmoAxisVector(axis);
    Vector2?[] ObjectGizmoRing(Vector3 origin,int axis,float radius)=>ObjectGizmoRing(ObjectGizmoTarget!,origin,axis,radius);
    Vector2?[] ObjectGizmoRing(Node3D target,Vector3 origin,int axis,float radius)
    {
        var normal=ObjectGizmoActiveAxis(target,axis);var u=ObjectGizmoActiveAxis(target,(axis+1)%3);var v=normal.Cross(u).Normalized();var points=new Vector2?[65];
        for(int i=0;i<points.Length;i++){float angle=Mathf.Tau*i/(points.Length-1);if(ObjectGizmoProject(origin+(u*Mathf.Cos(angle)+v*Mathf.Sin(angle))*radius,out var p))points[i]=p;}
        return points;
    }
    static float ObjectGizmoSegmentDistance(Vector2 p,Vector2 a,Vector2 b)
    {var d=b-a;float square=d.LengthSquared();return p.DistanceTo(square<.0001f?a:a+d*Math.Clamp((p-a).Dot(d)/square,0,1));}

    void DrawObjectGizmo(Control canvas)
    {
        bool multi=HasMultiObjectSelection;
        if(ObjectGizmoVisible&&ObjectGizmoTarget is {} target)
        {
            Vector3 origin=ObjectGizmoPivotWorld();
            if(ObjectGizmoProject(origin,out var center))
            {
                float length=ObjectGizmoWorldLength(origin);
                bool showMove=ObjectGizmoShowMove,showRotate=ObjectGizmoShowRotate,showScale=ObjectGizmoShowScale;
                if(showRotate)
                {
                    for(int axis=0;axis<3;axis++)
                    {
                        var ring=ObjectGizmoRing(target,origin,axis,length*.82f);var color=ObjectGizmoColors[axis];
                        bool active=(_objectGizmoDrag==ObjectGizmoOperation.Rotate&&_objectGizmoAxis==axis)||(_objectGizmoHover==ObjectGizmoOperation.Rotate&&_objectGizmoHoverAxis==axis);
                        color.A=active?1:.76f;
                        for(int i=1;i<ring.Length;i++)if(ring[i-1].HasValue&&ring[i].HasValue)canvas.DrawLine(ring[i-1]!.Value,ring[i]!.Value,color,active?2.8f:1.8f,true);
                    }
                }
                for(int axis=0;axis<3;axis++)
                {
                    var color=ObjectGizmoColors[axis];
                    if(showMove&&ObjectGizmoProject(origin+ObjectGizmoActiveAxis(target,axis)*length,out var arrow)&&(arrow-center).Length()>15)
                    {
                        bool active=(_objectGizmoDrag==ObjectGizmoOperation.Move&&_objectGizmoAxis==axis)||(_objectGizmoHover==ObjectGizmoOperation.Move&&_objectGizmoHoverAxis==axis);
                        var drawColor=active?color.Lightened(.18f):color;
                        var direction=(arrow-center).Normalized();var side=new Vector2(-direction.Y,direction.X);canvas.DrawLine(center+direction*10,arrow,drawColor,active?3.4f:2.6f,true);
                        canvas.DrawColoredPolygon(new[]{arrow,arrow-direction*11+side*4.5f,arrow-direction*11-side*4.5f},drawColor);
                        canvas.DrawString(ThemeDB.FallbackFont,arrow+direction*12+new Vector2(-4,4),"XYZ"[axis].ToString(),fontSize:12,modulate:drawColor);
                    }
                    if(showScale&&ObjectGizmoProject(origin+ObjectGizmoScaleAxis(target,axis)*length*(showMove?.58f:.82f),out var cube))
                    {
                        var scaleAxisDir=cube-center;
                        if(!showMove&&scaleAxisDir.Length()>15)canvas.DrawLine(center+scaleAxisDir.Normalized()*9,cube,ObjectGizmoScaleColor(axis),2.2f,true);
                        bool active=(_objectGizmoDrag==ObjectGizmoOperation.Scale&&_objectGizmoAxis==axis)||(_objectGizmoHover==ObjectGizmoOperation.Scale&&_objectGizmoHoverAxis==axis);
                        float boxR=active?5.5f:4.5f;
                        canvas.DrawRect(new Rect2(cube-Vector2.One*(boxR+2),Vector2.One*(boxR*2+4)),new Color("15151b"));canvas.DrawRect(new Rect2(cube-Vector2.One*boxR,Vector2.One*(boxR*2)),ObjectGizmoScaleColor(axis));
                        if(!showMove&&scaleAxisDir.Length()>15)canvas.DrawString(ThemeDB.FallbackFont,cube+scaleAxisDir.Normalized()*12+new Vector2(-4,4),"XYZ"[axis].ToString(),fontSize:11,modulate:ObjectGizmoScaleColor(axis));
                    }
                }
                canvas.DrawCircle(center,6,new Color("19191f"));
                canvas.DrawArc(center,6,0,Mathf.Tau,24,multi?new Color("ffdc62"):new Color("eee6fb"),multi?2.0f:1.5f,true);
                if(multi)
                {
                    canvas.DrawArc(center,10,0,Mathf.Tau,24,new Color(1f,0.86f,0.38f,0.55f),1.2f,true);
                    canvas.DrawCircle(center,2.2f,new Color("ffdc62"));
                }
                int groupCount=multi?SelectedEntries().Count:1;
                string name=multi?$"Group ({groupCount} objects)":_selectedCamera?.Name??_selected?.Data.Name??"Object";
                string modeLabel=_viewportShift?"Transform (Shift)":_transformTool.ToString();
                string spaceLabel=_gizmoLocalSpace?"Local":"World";
                canvas.DrawString(ThemeDB.FallbackFont,new Vector2(12,22),$"{name} · {modeLabel} ({spaceLabel})"+(multi?" · Shared pivot":"")+(_gizmoSnapEnabled?" · Snap":""),fontSize:12,modulate:new Color("e5dcf5"));
                if(canvas.Size.X>=520f)
                {
                    string hint=_viewportShift?"Arrows: move · Cubes: scale · Rings: rotate · Ctrl: snap/uniform"
                        :_transformTool==TransformToolMode.Move?"Arrows: XYZ · Body: slide on floor · Ctrl: snap · Alt: fine"
                        :_transformTool==TransformToolMode.Rotate?"Rings: rotate · Ctrl: 15° snap · Alt: fine"
                        :"Cubes: axis scale · Ctrl: uniform scale · Alt: fine";
                    canvas.DrawString(ThemeDB.FallbackFont,new Vector2(12,40),hint,fontSize:10,modulate:new Color("b8b2c7"));
                }
                if(ObjectGizmoDragging&&!string.IsNullOrEmpty(_objectGizmoReadout))
                    canvas.DrawString(ThemeDB.FallbackFont,center+new Vector2(14,-16),_objectGizmoReadout,fontSize:12,modulate:new Color("ffdc62"));
                else if(_objectGizmoHover!=ObjectGizmoOperation.None)
                    canvas.DrawString(ThemeDB.FallbackFont,center+new Vector2(13,-14),_objectGizmoHover==ObjectGizmoOperation.ScreenMove?"Screen Move":_objectGizmoHover+" "+"XYZ"[_objectGizmoHoverAxis],fontSize:11,modulate:new Color("f2dba1"));
            }
        }
        else if(multi&&!_poseEditing&&!_drawingPath)
        {
            Vector3 pivot=ObjectGizmoPivotWorld();
            if(ObjectGizmoProject(pivot,out var center))
            {
                var gold=new Color("ffdc62");
                var goldSoft=new Color(1f,0.86f,0.38f,0.55f);
                canvas.DrawCircle(center,5.5f,new Color(0.10f,0.10f,0.13f,0.88f));
                canvas.DrawArc(center,5.5f,0,Mathf.Tau,24,gold,1.7f,true);
                canvas.DrawArc(center,10.5f,0,Mathf.Tau,24,goldSoft,1.1f,true);
                canvas.DrawLine(center+new Vector2(-14,0),center+new Vector2(-7,0),gold,1.3f,true);
                canvas.DrawLine(center+new Vector2(7,0),center+new Vector2(14,0),gold,1.3f,true);
                canvas.DrawLine(center+new Vector2(0,-14),center+new Vector2(0,-7),gold,1.3f,true);
                canvas.DrawLine(center+new Vector2(0,7),center+new Vector2(0,14),gold,1.3f,true);
                canvas.DrawCircle(center,2.0f,gold);
            }
            int groupCount=SelectedEntries().Count;
            canvas.DrawString(ThemeDB.FallbackFont,new Vector2(12,22),$"Group ({groupCount} objects) · Shared pivot",fontSize:12,modulate:new Color("ffdc62"));
            if(canvas.Size.X>=520f)
                canvas.DrawString(ThemeDB.FallbackFont,new Vector2(12,40),"Drag object to slide group · W Move · E Rotate · R Scale · F Frame group",fontSize:10,modulate:new Color("b8b2c7"));
        }
        DrawViewportMarquee(canvas);
        DrawViewportDropOverlay(canvas);
    }

    Color ObjectGizmoScaleColor(int axis)=>_viewportCtrl?new Color("ffdc62"):ObjectGizmoColors[axis];
    static Vector3 ObjectGizmoScaled(Vector3 start,int axis,float factor,bool uniform)
    {
        if(uniform)
        {
            float minimum=Math.Min(start.X,Math.Min(start.Y,start.Z)),maximum=Math.Max(start.X,Math.Max(start.Y,start.Z));
            return start*Math.Clamp(factor,.05f/Math.Max(.000001f,minimum),1000/Math.Max(.000001f,maximum));
        }
        start[axis]=Math.Clamp(start[axis]*factor,.05f,1000);return start;
    }

    (ObjectGizmoOperation Kind,int Axis) HitObjectGizmo(Vector2 point)
    {
        if(ObjectGizmoTarget is not {} target)return(ObjectGizmoOperation.None,0);Vector3 origin=ObjectGizmoPivotWorld();if(!ObjectGizmoProject(origin,out var center))return(ObjectGizmoOperation.None,0);
        float length=ObjectGizmoWorldLength(origin);
        bool showMove=ObjectGizmoShowMove,showRotate=ObjectGizmoShowRotate,showScale=ObjectGizmoShowScale;
        if(showScale)
        {
            float scaleRatio=showMove?.58f:.82f;
            for(int axis=0;axis<3;axis++)if(ObjectGizmoProject(origin+ObjectGizmoScaleAxis(target,axis)*length*scaleRatio,out var cube)&&new Rect2(cube-Vector2.One*9,Vector2.One*18).HasPoint(point))return(ObjectGizmoOperation.Scale,axis);
        }
        if(showMove&&point.DistanceTo(center)<9)return(ObjectGizmoOperation.ScreenMove,0);
        if(showMove)
        {
            float nearest=8;int selected=-1;
            for(int axis=0;axis<3;axis++)if(ObjectGizmoProject(origin+ObjectGizmoActiveAxis(target,axis)*length,out var end)&&(end-center).Length()>15)
            {
                float distance=ObjectGizmoSegmentDistance(point,center+(end-center).Normalized()*13,end);if(distance<nearest){nearest=distance;selected=axis;}
            }
            if(selected>=0)return(ObjectGizmoOperation.Move,selected);
        }
        if(showRotate)
        {
            float nearest=7f;int selected=-1;
            for(int axis=0;axis<3;axis++){var ring=ObjectGizmoRing(target,origin,axis,length*.82f);for(int i=1;i<ring.Length;i++)if(ring[i-1].HasValue&&ring[i].HasValue){float distance=ObjectGizmoSegmentDistance(point,ring[i-1]!.Value,ring[i]!.Value);if(distance<nearest){nearest=distance;selected=axis;}}}
            if(selected>=0)return(ObjectGizmoOperation.Rotate,selected);
        }
        return(ObjectGizmoOperation.None,0);
    }

    bool HandleObjectGizmoInput(InputEvent input)
    {
        if(!ObjectGizmoAvailable){ReleaseObjectGizmoDrag();return false;}
        bool shift=input is InputEventWithModifiers modifiers&&modifiers.ShiftPressed;
        bool gizmoActive=ObjectGizmoPersistentMode||_viewportShift||shift;
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Left} button)
        {
            if(!button.Pressed){bool active=ObjectGizmoDragging;ReleaseObjectGizmoDrag();return active;}
            if(!gizmoActive)return false;var hit=HitObjectGizmo(button.Position);if(hit.Kind==ObjectGizmoOperation.None)return false;
            ReleaseObjectGizmoDrag();_objectGizmoDrag=hit.Kind;_objectGizmoAxis=hit.Axis;_objectGizmoMouse=button.Position;_objectGizmoNode=ObjectGizmoTarget;_objectGizmoFine=button.AltPressed ? .2f : 1;_objectGizmoReadout="";
            SetPlaying(false);return true;
        }
        if(input is InputEventMouseButton {ButtonIndex:MouseButton.Right or MouseButton.Middle,Pressed:true}){ReleaseObjectGizmoDrag();return false;}
        if(input is not InputEventMouseMotion motion)return false;
        if(!ObjectGizmoDragging)
        {
            var hover=gizmoActive?HitObjectGizmo(motion.Position):(ObjectGizmoOperation.None,0);_objectGizmoHover=hover.Item1;_objectGizmoHoverAxis=hover.Item2;return false;
        }
        if(_objectGizmoNode!=ObjectGizmoTarget){ReleaseObjectGizmoDrag();return true;}
        if(!_objectGizmoGestureStarted)
        {
            if(motion.Position.DistanceTo(_objectGizmoMouse)<2)return true;BeginSceneTransformGesture();BeginMultiTransformCapture();_objectGizmoGestureStarted=true;InitializeObjectGizmoDrag();
        }
        try
        {
            bool groupMode=HasMultiObjectSelection&&_multiDragActive;
            if(_objectGizmoDrag is ObjectGizmoOperation.Move or ObjectGizmoOperation.Scale)
            {
                float amount;
                if(_objectGizmoAxisValid&&ObjectGizmoRayAxis(motion.Position,_objectGizmoOrigin,_objectGizmoAxisWorld,out var parameter))amount=parameter-_objectGizmoAxisStart;
                else if(ObjectGizmoProject(_objectGizmoOrigin,out var a)&&ObjectGizmoProject(_objectGizmoOrigin+_objectGizmoAxisWorld*_objectGizmoLength,out var b)&&(b-a).Length()>1)amount=(motion.Position-_objectGizmoMouse).Dot((b-a).Normalized())/(b-a).Length()*_objectGizmoLength;
                else return true;
                amount*=_objectGizmoFine;
                if(_objectGizmoDrag==ObjectGizmoOperation.Move)
                {
                    float snapStep=_gizmoSnapEnabled?.25f:.01f;
                    if(ObjectGizmoSnapActive(motion.CtrlPressed))amount=Mathf.Snapped(amount,snapStep);
                    _objectGizmoReadout=$"{"XYZ"[_objectGizmoAxis]} {(amount>=0?"+":"")}{amount:0.##} m";
                    if(groupMode)ApplyMultiGroupTranslation(_objectGizmoAxisWorld*amount);
                    else SetObjectGizmoWorldPosition(_objectGizmoOrigin+_objectGizmoAxisWorld*amount);
                }
                else
                {
                    float handleScale=ObjectGizmoShowMove?.58f:.82f;
                    float factor=Math.Max(.000001f,1+amount/Math.Max(.0001f,_objectGizmoLength*handleScale));
                    if(_gizmoSnapEnabled)factor=Math.Max(.05f,Mathf.Snapped(factor,.05f));
                    _objectGizmoReadout=(motion.CtrlPressed?"Uniform ":"XYZ"[_objectGizmoAxis]+" ")+$"×{factor:0.##}";
                    if(groupMode)ApplyMultiGroupScale(_objectGizmoAxisWorld,factor,motion.CtrlPressed);
                    else SetSelectedTransformFromGizmo("Scale",ObjectGizmoScaled(_objectGizmoStartLocal.Basis.Scale,_objectGizmoAxis,factor,motion.CtrlPressed));
                }
            }
            else if(_objectGizmoDrag==ObjectGizmoOperation.ScreenMove)
            {
                if(!_objectGizmoPlaneValid||!ObjectGizmoPlanePoint(motion.Position,_objectGizmoOrigin,_objectGizmoPlaneNormal,out var point))return true;
                var target=_objectGizmoOrigin+(point-_objectGizmoPlaneStart)*_objectGizmoFine;
                float snapStep=_gizmoSnapEnabled?.25f:.01f;
                if(ObjectGizmoSnapActive(motion.CtrlPressed))target=new Vector3(Mathf.Snapped(target.X,snapStep),Mathf.Snapped(target.Y,snapStep),Mathf.Snapped(target.Z,snapStep));
                var delta=target-_objectGizmoOrigin;_objectGizmoReadout=$"Δ ({delta.X:0.##}, {delta.Y:0.##}, {delta.Z:0.##}) m";
                if(groupMode)ApplyMultiGroupTranslation(delta);
                else SetObjectGizmoWorldPosition(target);
            }
            else if(_objectGizmoDrag==ObjectGizmoOperation.Rotate)
            {
                float angle;
                if(_objectGizmoRotationValid&&ObjectGizmoPlanePoint(motion.Position,_objectGizmoOrigin,_objectGizmoAxisWorld,out var point)&&(point-_objectGizmoOrigin).LengthSquared()>.000001f){var direction=(point-_objectGizmoOrigin).Normalized();angle=Mathf.Atan2(_objectGizmoAxisWorld.Dot(_objectGizmoRotationStart.Cross(direction)),_objectGizmoRotationStart.Dot(direction));}
                else angle=(motion.Position-_objectGizmoMouse).Dot(new Vector2(1,-1))*.01f;
                angle*=_objectGizmoFine;
                if(ObjectGizmoSnapActive(motion.CtrlPressed))angle=Mathf.Snapped(angle,Mathf.DegToRad(15));
                float deg=Mathf.RadToDeg(angle);_objectGizmoReadout=$"{"XYZ"[_objectGizmoAxis]} {(deg>=0?"+":"")}{deg:0.#}°";
                if(groupMode)ApplyMultiGroupRotation(_objectGizmoAxisWorld,angle);
                else
                {
                    var worldBasis=new Basis(_objectGizmoAxisWorld,angle)*_objectGizmoStartWorld.Basis;
                    var parent=_objectGizmoNode!.GetParentNode3D();var local=parent==null?worldBasis:parent.GlobalBasis.Inverse()*worldBasis;SetSelectedTransformFromGizmo("Rotation",local.Orthonormalized().GetEuler()*180f/Mathf.Pi);
                }
            }
        }
        catch(Exception error){ReleaseObjectGizmoDrag();Error(error.Message);}return true;
    }
    void InitializeObjectGizmoDrag()
    {
        var target=_objectGizmoNode!;_objectGizmoStartLocal=target.Transform;_objectGizmoStartWorld=target.GlobalTransform;_objectGizmoOrigin=HasMultiObjectSelection&&_multiDragActive?_multiPivotStartWorld:target.GlobalPosition;_objectGizmoLength=ObjectGizmoWorldLength(_objectGizmoOrigin);
        _objectGizmoAxisWorld=_objectGizmoDrag==ObjectGizmoOperation.Scale?ObjectGizmoScaleAxis(target,_objectGizmoAxis):ObjectGizmoActiveAxis(target,_objectGizmoAxis);
        _objectGizmoPlaneNormal=_editorCamera.GlobalBasis.Z.Normalized();_objectGizmoAxisValid=ObjectGizmoRayAxis(_objectGizmoMouse,_objectGizmoOrigin,_objectGizmoAxisWorld,out _objectGizmoAxisStart);
        _objectGizmoPlaneValid=ObjectGizmoPlanePoint(_objectGizmoMouse,_objectGizmoOrigin,_objectGizmoPlaneNormal,out _objectGizmoPlaneStart);
        _objectGizmoRotationValid=ObjectGizmoPlanePoint(_objectGizmoMouse,_objectGizmoOrigin,_objectGizmoAxisWorld,out var start)&&(start-_objectGizmoOrigin).LengthSquared()>.000001f;
        _objectGizmoRotationStart=_objectGizmoRotationValid?(start-_objectGizmoOrigin).Normalized():Vector3.Right;
    }
    void SetObjectGizmoWorldPosition(Vector3 world)
    {
        var parent=_objectGizmoNode!.GetParentNode3D();SetSelectedTransformFromGizmo("Position",parent==null?world:parent.GlobalTransform.AffineInverse()*world);
    }
    bool ObjectGizmoPlanePoint(Vector2 point,Vector3 origin,Vector3 normal,out Vector3 hit)
    {
        var screen=ObjectGizmoToViewport(point);var from=_editorCamera.ProjectRayOrigin(screen);var direction=_editorCamera.ProjectRayNormal(screen);float denominator=normal.Dot(direction);hit=origin;
        if(Math.Abs(denominator)<.00001f)return false;float distance=normal.Dot(origin-from)/denominator;if(!float.IsFinite(distance)||distance<0)return false;hit=from+direction*distance;return hit.IsFinite();
    }
    bool ObjectGizmoRayAxis(Vector2 point,Vector3 origin,Vector3 axis,out float parameter)
    {
        var screen=ObjectGizmoToViewport(point);var from=_editorCamera.ProjectRayOrigin(screen);var direction=_editorCamera.ProjectRayNormal(screen);var delta=from-origin;float dot=axis.Dot(direction),denominator=1-dot*dot;parameter=0;
        if(denominator<.0001f)return false;parameter=(axis.Dot(delta)-dot*direction.Dot(delta))/denominator;return float.IsFinite(parameter);
    }
    void ReleaseObjectGizmoDrag()
    {
        bool started=_objectGizmoGestureStarted;_objectGizmoGestureStarted=false;_objectGizmoDrag=ObjectGizmoOperation.None;_objectGizmoNode=null;_objectGizmoHover=ObjectGizmoOperation.None;EndMultiTransformCapture();if(started)EndSceneTransformGesture();
    }

    CameraEntry? PickViewportCamera(Vector2 point)
    {
        var screen=ObjectGizmoToViewport(point);var from=_editorCamera.ProjectRayOrigin(screen);var direction=_editorCamera.ProjectRayNormal(screen);
        var query=PhysicsRayQueryParameters3D.Create(from,from+direction*_editorCamera.Far,1);var excluded=new Godot.Collections.Array<Rid>();
        // A camera created from the current view hides its editor body while the
        // working camera is inside it. Its still-present picker must not block
        // every other camera or frustum edge in that view.
        foreach(var hidden in _cameras.Where(c=>!c.Rig.IsVisibleInTree()||c.Locked))foreach(var body in Descendants(hidden.Rig).OfType<CollisionObject3D>())excluded.Add(body.GetRid());
        query.Exclude=excluded;var physical=_world.GetWorld3D().DirectSpaceState.IntersectRay(query);
        float physicalDistance=physical.Count>0?from.DistanceTo(physical["position"].AsVector3()):float.PositiveInfinity;
        if(physical.Count>0&&physical["collider"].AsGodotObject() is Node collider)
        {
            for(Node? node=collider;node!=null;node=node.GetParent())if(node.HasMeta("camera_id")){string id=node.GetMeta("camera_id").AsString();var camera=_cameras.FirstOrDefault(c=>c.Id==id&&c.Rig.IsVisibleInTree()&&!c.Locked);if(camera!=null)return camera;}
        }
        CameraEntry? selected=null;float nearest=float.PositiveInfinity;
        foreach(var camera in _cameras.Where(c=>c.Rig.IsVisibleInTree()&&!c.Locked))
        {
            foreach(var mesh in Descendants(camera.Rig).OfType<MeshInstance3D>().Where(m=>m.Mesh!=null&&m.Name!="CameraFrustum"&&m.IsVisibleInTree()))
            {
                var inverse=mesh.GlobalTransform.AffineInverse();if(ObjectGizmoRayBox(inverse*from,inverse.Basis*direction,mesh.GetAabb(),out float distance)&&distance<nearest&&distance<=physicalDistance+.025f){nearest=distance;selected=camera;}
            }
        }
        if(selected!=null)return selected;
        if(!_showCameraFrustums)return null;
        float bestPixels=4.5f;
        foreach(var camera in _cameras.Where(c=>c.Rig.IsVisibleInTree()&&!c.Locked))foreach(var segment in ObjectGizmoCameraSegments(camera))
        {
            if(!ObjectGizmoProject(segment.A,out var a)||!ObjectGizmoProject(segment.B,out var b))continue;float pixels=ObjectGizmoSegmentDistance(point,a,b);if(pixels>bestPixels)continue;
            var delta=b-a;float t=delta.LengthSquared()<.001f?0:Math.Clamp((point-a).Dot(delta)/delta.LengthSquared(),0,1);var world=segment.A.Lerp(segment.B,t);float distance=(world-from).Dot(direction);
            if(distance<0||distance>physicalDistance-.02f)continue;bestPixels=pixels;selected=camera;
        }
        return selected;
    }
    IEnumerable<(Vector3 A,Vector3 B)> ObjectGizmoCameraSegments(CameraEntry camera)
    {
        const float length=2.1f;float w=length*StudioCameraRig.SensorWidthMm/(2*camera.Rig.FocalLengthMm),h=w/Math.Max(.01f,camera.Rig.AspectRatio);var corners=new[]{new Vector3(-w,-h,-length),new Vector3(w,-h,-length),new Vector3(w,h,-length),new Vector3(-w,h,-length)};var transform=camera.Rig.GlobalTransform;
        for(int i=0;i<4;i++){yield return(transform.Origin,transform*corners[i]);yield return(transform*corners[i],transform*corners[(i+1)%4]);}
        yield return(transform*new Vector3(-w*.15f,h,-length),transform*new Vector3(0,h*1.22f,-length));yield return(transform*new Vector3(0,h*1.22f,-length),transform*new Vector3(w*.15f,h,-length));
    }
    static bool ObjectGizmoRayBox(Vector3 origin,Vector3 direction,Aabb bounds,out float distance)
    {
        float near=0,far=float.PositiveInfinity;var end=bounds.End;distance=0;
        for(int axis=0;axis<3;axis++){if(Math.Abs(direction[axis])<.0000001f){if(origin[axis]<bounds.Position[axis]||origin[axis]>end[axis])return false;continue;}float a=(bounds.Position[axis]-origin[axis])/direction[axis],b=(end[axis]-origin[axis])/direction[axis];if(a>b)(a,b)=(b,a);near=Math.Max(near,a);far=Math.Min(far,b);if(near>far)return false;}
        distance=near;return float.IsFinite(near)&&far>=0;
    }
}
