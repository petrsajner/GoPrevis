using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    const string DemoCarId="demo-car",DemoFollowCameraId="demo-car-follow",DemoOverviewCameraId="demo-car-overview";

    /// <summary>A portable authored shot. Every visible scene part uses a built-in prop.</summary>
    void CreateCarChaseDemo(string? savePath=null)
    {
        StopPoseEditing();if(_drawingPath)CancelDrawingPath();_playing=false;_play.Text="▶";SetAutoKey(false);
        if(_pilot)TogglePilot();ClearObjects();ClearCameras();_fps=25;_duration=12;_scrub.MaxValue=12;_scrub.Step=1.0/25;
        bool refreshing=_refreshing;_refreshing=true;_durationField.Value=12;_refreshing=refreshing;
        ApplyProjectSetup(new ProjectSetupData{Width=1920,Height=1080});
        _lighting.DirectionalEnabled=false;
        ApplySceneSettings(new SceneSettingsData{BackgroundColor=new[]{.17f,.22f,.28f,1f},Brightness=1.25f,GroundVisible=false,ObjectLabelsVisible=false});

        Entry Prop(string id,string kind,string name,Vector3 position,Vector3 scale,Color? color=null,float yaw=0)
        {
            var e=AddObject(kind,position,name,false);e.Data.Id=id;e.Node.SetMeta("entry_id",id);e.Data.Scale=Array3(scale);e.Node.Scale=scale;e.Data.Rotation=new[]{0f,yaw,0};e.Node.RotationDegrees=new Vector3(0,yaw,0);
            e.Data.Appearance.ShowLabel=false;if(color is {} c)e.Data.Appearance.ColorOverride=new[]{c.R,c.G,c.B};ApplyObjectAppearance(e);return e;
        }
        Entry Block(string id,string name,Vector3 position,Vector3 size,string color,float yaw=0)=>Prop(id,"box",name,position,size,new Color(color),yaw);

        // The first scene item is the editable hero, so its Path row stays near the top.
        var car=Prop(DemoCarId,"car","Blue car · eased drive",new Vector3(-10,.062f,12),Vector3.One);
        car.Data.Path=new ActorPathData{Enabled=true,OrientToPath=true,Start=1,Points=new(){
            new[]{-10f,.062f,12},new[]{-10f,.062f,8},new[]{-10f,.062f,2},
            new[]{-8.5f,.062f,-1.5f},new[]{-5f,.062f,-3},new[]{1.3f,.062f,-3},new[]{5.3f,.062f,-3}}};
        var path=car.Data.Path;var fractions=ActorPathRuntime.WaypointFractions(path);double length=ActorPathRuntime.Length(path);
        var distances=fractions.Select(f=>f*length).ToArray();double acceleration=2,cruiseSpeed=2*(distances[1]-distances[0])/acceleration;
        path.PointTimes.Add(0);path.PointTimes.Add(acceleration);
        for(int i=2;i<distances.Length-1;i++)path.PointTimes.Add(path.PointTimes[^1]+(distances[i]-distances[i-1])/cruiseSpeed);
        path.PointTimes.Add(path.PointTimes[^1]+2*(distances[^1]-distances[^2])/cruiseSpeed);path.Duration=path.PointTimes[^1];
        for(int i=0;i<path.Points.Count;i++)path.PointInterpolation.Add(new());
        // Quadratic easing expressed as cubic Bezier with linear time handles. Its end
        // derivative matches the cruise speed instead of stopping at every path point.
        path.PointInterpolation[0]=new(){Mode="Curved",Control1=new[]{1f/3,0},Control2=new[]{2f/3,1f/3}};
        path.PointInterpolation[^2]=new(){Mode="Curved",Control1=new[]{1f/3,2f/3},Control2=new[]{2f/3,1f}};

        Block("demo-ground","Park ground",new Vector3(-1,-.28f,3),new Vector3(66,.28f,54),"536356");
        Block("demo-road-north","Road · approach",new Vector3(-10,.006f,7),new Vector3(7,.05f,28),"353d47");
        Block("demo-road-east","Road · exit",new Vector3(1,.006f,-3),new Vector3(29,.05f,7),"353d47");
        Block("demo-curb-west","Curb · approach outside",new Vector3(-13.65f,0,7),new Vector3(.22f,.17f,28),"9da9a4");
        Block("demo-curb-east","Curb · approach inside",new Vector3(-6.35f,0,11),new Vector3(.22f,.17f,20),"9da9a4");
        Block("demo-curb-far","Curb · exit outside",new Vector3(1,0,-6.65f),new Vector3(29,.17f,.22f),"9da9a4");
        Block("demo-curb-near","Curb · exit inside",new Vector3(3.5f,0,.65f),new Vector3(20,.17f,.22f),"9da9a4");
        var geometry=new ActorPathData{Points=path.Points,Duration=1};
        for(int i=0;i<15;i++)
        {
            var sample=ActorPathRuntime.Evaluate(geometry,(i+.4)/15);var right=sample.Tangent.Cross(Vector3.Up).Normalized();
            var p=sample.Position-right*1.42f;p.Y=.057f;float yaw=Mathf.RadToDeg(Mathf.Atan2(sample.Tangent.X,sample.Tangent.Z))-180;
            Block("demo-marking-"+i,"Road marking · "+(i+1).ToString("D2"),p,new Vector3(.1f,.006f,.85f),"dce2df",yaw);
        }
        // Context is placed outside both the hero's path and the tracking camera's sweep.
        foreach(var tree in new[]{("01",new Vector3(-17,0,15)),("02",new Vector3(-17,0,4)),("03",new Vector3(-14.5f,0,-11)),("04",new Vector3(-3,0,-11)),("05",new Vector3(9,0,-11)),("06",new Vector3(15,0,3))})
            Prop("demo-tree-"+tree.Item1,"tree","Park tree · "+tree.Item1,tree.Item2,new Vector3(1.35f,1.35f,1.35f));
        Block("demo-pavilion","Park pavilion",new Vector3(3.7f,0,7.2f),new Vector3(4.4f,2.5f,3.2f),"7e9294");
        Block("demo-pavilion-roof","Pavilion roof",new Vector3(3.7f,2.5f,7.2f),new Vector3(5,.18f,3.8f),"c0c9bf");
        Block("demo-pavilion-window","Pavilion window",new Vector3(3.7f,.8f,5.57f),new Vector3(3.1f,1.1f,.05f),"344b5d");
        Prop("demo-bench","chair","Park chair",new Vector3(11,0,4.5f),new Vector3(1.4f,1.4f,1.4f),null,-50);

        var follow=CreateCamera("Car follow",new CameraTrackData{Id=DemoFollowCameraId,Name="Car follow",FocalLength=35,ShowLabel=false},true);
        follow.AnimationInitialized=true;follow.Animation=new();follow.LensKeys.Clear();follow.Rig.ClearKeys();follow.BaseLens=35;
        var opening=ActorPathRuntime.Evaluate(path,0);var openingForward=opening.Tangent.Normalized();var openingRight=openingForward.Cross(Vector3.Up).Normalized();
        var openingPosition=opening.Position+openingForward*7.9f-openingRight*5.8f+Vector3.Up*3.5f;
        follow.Rig.SetPose(openingPosition,opening.Position+Vector3.Up*.8f+openingForward*.65f);
        follow.BasePosition=follow.Rig.GlobalPosition;follow.BaseRotation=follow.Rig.GlobalRotationDegrees;
        follow.Tracking=new CameraTrackingData{FollowEnabled=true,FollowTargetId=DemoCarId,FollowOffset=new[]{-5.8f,3.5f,-7.9f},
            LookAtEnabled=true,LookAtTargetId=DemoCarId,LookAtOffset=new[]{0f,.8f,-.65f},TargetRelativeOffsets=true,FollowSmoothness=0,LookAtSmoothness=0};
        var overview=CreateCamera("Wide overview",new CameraTrackData{Id=DemoOverviewCameraId,Name="Wide overview",FocalLength=27,ShowLabel=false},false);
        overview.Rig.SetPose(new Vector3(18,25,30),new Vector3(-2,0,3));SyncCameraFromRig(overview);overview.AnimationInitialized=true;
        SetActiveCamera(follow.Id);SetTime(0);Select(car);ShowInspectorSection("Path");_selectedPathPoint=0;RefreshSequenceInspector();RefreshTimelineSize();
        _orbitTarget=new Vector3(-2,0,3);_yaw=.6f;_pitch=.7f;_distance=42;UpdateOrbit();
        _projectPath="";if(savePath!=null)SaveTo(savePath);
        _undo.Clear();_redo.Clear();RefreshHistoryControls();Status("Car chase demo · Space to play · 0–1 s parked, ease into the turn, then stop. Select Wide overview to inspect the route.");
    }
}
