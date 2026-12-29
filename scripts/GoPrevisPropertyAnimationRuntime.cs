using Godot;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace GoPrevis;

public partial class GoPrevisApp
{
    IEnumerable<AnimationChannelBinding> CameraPropertyBindings(CameraEntry c)
    {
        var p=c.PropertyAnimation;
        foreach(string group in new[]{"Position","Rotation","Scale"})for(int a=0;a<3;a++)
        {
            int axis=a;string g=group;var list=TransformLayerRuntime.Channel(c.Animation,g);
            Vector3 Basis()=>g=="Position"?c.BasePosition:g=="Rotation"?c.BaseRotation:c.BaseScale;
            yield return BindProperty(c.Id,c.Name,"Transform/"+g,"Transform."+g+"."+"XYZ"[a],"XYZ"[a].ToString(),g=="Rotation"?"°":g=="Position"?"m":"",p,
                ()=>p.Channels.ContainsKey("Transform."+g+"."+"XYZ"[axis])?Basis()[axis]:TransformLayerRuntime.EvaluateVector(list,_time,Basis(),g=="Rotation")[axis],value=>{var v=Basis();v[axis]=(float)value;if(g=="Position")c.BasePosition=v;else if(g=="Rotation")c.BaseRotation=v;else c.BaseScale=v;},g=="Scale"?.001:-100000,g=="Scale"?1000:100000,false,()=>LegacyVectorCurve(list,axis,v=>v,g=="Rotation"));
        }
        yield return BindProperty(c.Id,c.Name,"Camera","Lens","Focal length","mm",p,()=>p.Channels.ContainsKey("Lens")?c.BaseLens:EvaluateLensLegacy(c,_time),v=>c.BaseLens=(float)v,.1,OpenEnd,false,()=>
        {var curve=new ScalarAnimationCurve();foreach(var k in c.LensKeys){var key=PropertyCurveRuntime.Upsert(curve,k.Time,k.Value);key.Id=k.Id;key.Interpolation=k.Interpolation.Mode=="Curved"?"Bezier":k.Interpolation.Mode;}return curve;});
        yield return BindProperty(c.Id,c.Name,"Display","ShowLabel","Show label","",p,()=>c.ShowLabel?1:0,v=>c.ShowLabel=v>=.5,0,1,true);
        foreach(var b in ReflectPropertyBindings(c.Id,c.Name,"Follow / Look at","Tracking",p,()=>c.Tracking))yield return b;
        foreach(var b in ReflectPropertyBindings(c.Id,c.Name,"Camera movement","Movement",p,()=>c.Movement))yield return b;
        foreach(var b in ReflectPropertyBindings(c.Id,c.Name,"Lens and focus","Optics",p,()=>c.Optics))yield return b;
        foreach(var b in ReflectPropertyBindings(c.Id,c.Name,"Camera background","Reference",p,()=>c.Reference))yield return b;
        foreach(string group in new[]{"Position","Rotation"})foreach(var b in BindVector(c.Id,c.Name,"Final corrections/"+group,"Correction."+group,p,()=>Array3(group=="Position"?c.PositionCorrection:c.RotationCorrection),v=>{if(group=="Position")c.PositionCorrection=Vector(v);else c.RotationCorrection=Vector(v);},group=="Position"?"m":"°"))yield return b;
    }
    bool _studioKeyBase;
    bool StudioKeyBase=>_studioHeld||_sceneAnimation.Channels.ContainsKey("Scene.StudioKeyEnabled")?_studioKeyBase:_lighting.DirectionalEnabled;
    void SetStudioKeyBase(bool value){_studioKeyBase=value;_lighting.DirectionalEnabled=value;}
    IEnumerable<AnimationChannelBinding> ScenePropertyBindings()
    {
        foreach(var b in ReflectPropertyBindings("scene","3D Scene","Scene","Scene",_sceneAnimation,()=>_sceneSettings))yield return b;
        var studio=BindProperty("scene","3D Scene","Scene/Lighting","Scene.StudioKeyEnabled","Studio key light","",_sceneAnimation,()=>StudioKeyBase?1:0,v=>SetStudioKeyBase(v>=.5),0,1,true);
        var ensure=studio.EnsureCurve;studio.EnsureCurve=()=>{if(!_sceneAnimation.Channels.ContainsKey("Scene.StudioKeyEnabled"))_studioKeyBase=_lighting.DirectionalEnabled;return ensure();};yield return studio;
    }

    /// <summary>The end of ranges that have no natural maximum.</summary>
    const double OpenEnd=1e9;
    static (double Min,double Max,string Unit) PropertyLimits(string path)
    {
        string name=path.Split('.').Last();
        if(path.Contains("Color"))return(0,1,"");
        return name switch{
            "Brightness"=>(0,OpenEnd,"×"),"Opacity" or "GroundOpacity"=>(0,1,""),"Energy"=>(0,OpenEnd,""),"Range"=>(.1,OpenEnd,"m"),
            "FollowSmoothness" or "LookAtSmoothness"=>(0,OpenEnd,"s"),"Radius"=>(.1,OpenEnd,"m"),"Start"=>(0,OpenEnd,"s"),"Duration"=>(.01,OpenEnd,"s"),
            "SensorWidth"=>(.1,OpenEnd,"mm"),"Aperture"=>(.05,OpenEnd,"f/"),"FocusDistance"=>(.01,OpenEnd,"m"),"ShiftX" or "ShiftY"=>(-OpenEnd,OpenEnd,"× width"),
            "OffsetSeconds"=>(-86400,86400,"s"),"StartAngleDegrees"=>(-36000,36000,"°"),"OrbitDegrees"=>(-3600,3600,"°"),
            "StartHeight" or "EndHeight" or "GroundHeight"=>(-1000,1000,"m"),_=>(-10000,10000,"")};
    }
    static void SetAnimatedPathDuration(ActorPathData path,double duration)
    {
        double ratio=duration/Math.Max(.000001,path.Duration);for(int i=0;i<path.PointTimes.Count;i++)path.PointTimes[i]*=ratio;path.Duration=duration;
    }
    static readonly System.Text.RegularExpressions.Regex PascalSplitRegex=new("(?<=[a-z])([A-Z])",System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly Dictionary<Type,(PropertyInfo Property,string Label)[]> ReflectedPropertyCache=new();
    static (PropertyInfo Property,string Label)[] CachedProperties(Type type)
    {
        if(!ReflectedPropertyCache.TryGetValue(type,out var cached))
        {
            cached=type.GetProperties(BindingFlags.Instance|BindingFlags.Public)
                .Where(f=>f.CanRead&&f.CanWrite)
                .Select(f=>(f,PascalSplitRegex.Replace(f.Name," $1")))
                .ToArray();
            ReflectedPropertyCache[type]=cached;
        }
        return cached;
    }
    IEnumerable<AnimationChannelBinding> ReflectPropertyBindings(string id,string name,string group,string prefix,PropertyAnimationData p,Func<object> root,int depth=0)
    {
        if(depth>4)yield break;
        foreach(var (field,label) in CachedProperties(root().GetType()))
        {
            string path=prefix+"."+field.Name;var limits=PropertyLimits(path);
            Type type=field.PropertyType;
            if(root() is ActorPathData&&field.Name=="ProgressOverride")yield return BindProperty(id,name,group,prefix+".Progress","Path progress","0–1",p,()=>ActorPathRuntime.Progress((ActorPathData)root(),_time),v=>((ActorPathData)root()).ProgressOverride=(float)v,0,1);
            else if(type==typeof(bool))yield return BindProperty(id,name,group,path,label,"",p,()=>Convert.ToBoolean(field.GetValue(root()))?1:0,v=>field.SetValue(root(),v>=.5),0,1,true);
            else if(type==typeof(float)||type==typeof(double)||type==typeof(int))
                yield return BindProperty(id,name,group,path,label,limits.Unit,p,()=>Convert.ToDouble(field.GetValue(root())),v=>
                {
                    if(root() is ActorPathData route&&field.Name=="Duration")SetAnimatedPathDuration(route,v);
                    else if(root() is CameraMovementData move&&field.Name=="Duration"){SetAnimatedPathDuration(move.Path,v);SetAnimatedPathDuration(move.AimPath,v);move.Duration=v;}
                    else if(root() is CameraMovementData moved&&field.Name=="Start"){moved.Start=v;moved.Path.Start=v;moved.AimPath.Start=v;}
                    else field.SetValue(root(),Convert.ChangeType(v,type));
                },limits.Min,limits.Max);
            else if(type==typeof(float[]))
            {
                var current=field.GetValue(root()) as float[];if(current==null||current.Length>4)continue;bool color=field.Name.Contains("Color");
                foreach(var b in BindVector(id,name,group+"/"+label,path,p,()=>(float[])field.GetValue(root())!,v=>field.SetValue(root(),v),color?"":field.Name.Contains("Rotation")?"°":"m",color?0:-10000,color?1:10000,color))yield return b;
            }
            else if(type==typeof(string)&&field.Name is "Mode" or "Easing")
            {
                string[] options=field.Name=="Mode"?new[]{"None","Orbit","Path"}:KeyInterpolation.Modes;
                yield return BindProperty(id,name,group,path,label+" ("+string.Join(" / ",options)+")","",p,()=>Math.Max(0,Array.IndexOf(options,(string?)field.GetValue(root()))),v=>field.SetValue(root(),options[Math.Clamp((int)Math.Round(v),0,options.Length-1)]),0,options.Length-1,true);
            }
            else if(type==typeof(ActorPathData))
            {
                foreach(var b in ReflectPropertyBindings(id,name,group+"/"+label,path,p,()=>field.GetValue(root())!,depth+1))yield return b;
            }
            else if(type==typeof(List<float[]>))
            {
                var points=(List<float[]>)field.GetValue(root())!;
                for(int i=0;i<points.Count;i++){int point=i;foreach(var b in BindVector(id,name,group+"/"+label+"/Point "+(i+1),path+"."+i,p,()=>{var list=(List<float[]>)field.GetValue(root())!;return point<list.Count?list[point]:new float[3];},v=>{var list=(List<float[]>)field.GetValue(root())!;if(point<list.Count)list[point]=v;},"m"))yield return b;}
            }
        }
    }
    sealed class AnimatedStateScope:IDisposable
    {
        readonly List<Action> _restore=new();
        public void Add(Action restore)=>_restore.Add(restore);
        public void Dispose(){for(int i=_restore.Count-1;i>=0;i--)_restore[i]();_restore.Clear();}
    }
    static T CloneAnimationState<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    static bool GeneralProperty(string path)=>AnimationChannelPolicy.IsGeneralPropertyPath(path);
    int NonLegacyBindingFingerprint()
    {
        var hash=new HashCode();
        hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_sceneAnimation));
        hash.Add(_entries.Count);
        for(int i=0;i<_entries.Count;i++)
        {
            var d=_entries[i].Data;
            hash.Add(d.Id);hash.Add(d.Name);hash.Add(d.Kind);
            hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d.PropertyAnimation));
            hash.Add(d.Light!=null);hash.Add(d.Link!=null);
            hash.Add(d.Path.Points.Count);hash.Add(d.MotionClips.Count);
            for(int c=0;c<d.MotionClips.Count;c++)
            {
                var clip=d.MotionClips[c];
                hash.Add(clip.Id);hash.Add(clip.Name);
                hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(clip.PropertyAnimation));
            }
        }
        hash.Add(_cameras.Count);
        for(int i=0;i<_cameras.Count;i++)
        {
            var c=_cameras[i];
            hash.Add(c.Id);hash.Add(c.Name);
            hash.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c.PropertyAnimation));
            hash.Add(c.Movement.Path.Points.Count);hash.Add(c.Movement.AimPath.Points.Count);
        }
        return hash.ToHashCode();
    }
    IReadOnlyList<AnimationChannelBinding> NonLegacyAnimationBindings()=>_bindingCache.GetOrBuild(NonLegacyBindingFingerprint(),BuildNonLegacyAnimationBindings);
    List<AnimationChannelBinding> BuildNonLegacyAnimationBindings()
    {
        var all=new List<AnimationChannelBinding>();
        foreach(var e in _entries)
        {
            var p=e.Data.PropertyAnimation;string id=e.Data.Id,name=e.Data.Name;
            all.Add(BindProperty(id,name,"Display","Visible","Visible","",p,()=>e.Data.Visible?1:0,v=>e.Data.Visible=v>=.5,0,1,true));
            all.Add(BindProperty(id,name,"Display","ShowLabel","Show label","",p,()=>e.Data.Appearance.ShowLabel?1:0,v=>e.Data.Appearance.ShowLabel=v>=.5,0,1,true));
            if(!IsEditorHelperKind(e.Data.Kind))
            {
                all.AddRange(BindVector(id,name,"Material/Color","Color",p,()=>PropertyBaseColor(e),v=>e.Data.Appearance.ColorOverride=v,"",0,1,true));
                all.Add(BindProperty(id,name,"Material","Opacity","Opacity","",p,()=>e.Data.Appearance.Opacity,v=>e.Data.Appearance.Opacity=(float)v,0,1));
            }
            if(e.Data.Light is not null)
            {
                all.Add(BindProperty(id,name,"Light","Light.Enabled","Enabled","",p,()=>e.Data.Light!.Enabled?1:0,v=>e.Data.Light!.Enabled=v>=.5,0,1,true));
                all.Add(BindProperty(id,name,"Light","Light.Energy","Intensity","",p,()=>e.Data.Light!.Energy,v=>e.Data.Light!.Energy=(float)v,0,16));
                all.Add(BindProperty(id,name,"Light","Light.Range","Range","m",p,()=>e.Data.Light!.Range,v=>e.Data.Light!.Range=(float)v,.1,500));
                all.Add(BindProperty(id,name,"Light","Light.Shadows","Cast shadows","",p,()=>e.Data.Light!.Shadows?1:0,v=>e.Data.Light!.Shadows=v>=.5,0,1,true));
                all.AddRange(BindVector(id,name,"Light/Color","Light.Color",p,()=>e.Data.Light!.Color,v=>e.Data.Light!.Color=v,"",0,1,true));
            }
            if(e.Data.Path.Points.Count>0)all.AddRange(PathPropertyBindings(id,name,"Path","Path",p,()=>e.Data.Path));
            foreach(var clip in e.Data.MotionClips)
            {
                string clipId=clip.Id;var fallbackClip=clip;MotionClipData CurrentClip()=>e.Data.MotionClips.FirstOrDefault(c=>c.Id==clipId)??fallbackClip;
                string group="Motion/"+(e.Data.MotionClips.IndexOf(clip)+1)+" "+clip.Name;var data=clip.PropertyAnimation;int first=all.Count;
                all.Add(BindProperty(id,name,group,"Speed","Playback rate","×",data,()=>CurrentClip().Speed,v=>{if(v<=0){if(!data.Channels.TryGetValue("Speed",out var rate))data.Channels["Speed"]=rate=new();PropertyCurveRuntime.Upsert(rate,_time,0);}else CurrentClip().Speed=v;RebuildTrack(e);},0,100));
                all.Add(BindProperty(id,name,group,"SourceOffset","Source offset","s",data,()=>CurrentClip().SourceOffset,v=>{CurrentClip().SourceOffset=v;RebuildTrack(e);},0,86400));
                all.Add(BindProperty(id,name,group,"BlendIn","Blend in","s",data,()=>CurrentClip().BlendIn,v=>{CurrentClip().BlendIn=v;RebuildTrack(e);},0,OpenEnd));
                all.Add(BindProperty(id,name,group,"Loop","Loop","",data,()=>CurrentClip().Loop?1:0,v=>{CurrentClip().Loop=v>=.5;RebuildTrack(e);},0,1,true));
                all.Add(BindProperty(id,name,group,"InPlace","In place","",data,()=>CurrentClip().InPlace?1:0,v=>{CurrentClip().InPlace=v>=.5;RebuildTrack(e);},0,1,true));
                for(int j=first;j<all.Count;j++)all[j].Path="Motion."+clip.Id+"."+all[j].Path;
            }
            if(e.Data.Link is not null)all.AddRange(LinkPropertyBindings(e));
        }
        foreach(var c in _cameras)
        {
            var p=c.PropertyAnimation;
            all.Add(BindProperty(c.Id,c.Name,"Display","ShowLabel","Show label","",p,()=>c.ShowLabel?1:0,v=>c.ShowLabel=v>=.5,0,1,true));
            all.AddRange(ReflectPropertyBindings(c.Id,c.Name,"Follow / Look at","Tracking",p,()=>c.Tracking));
            all.AddRange(ReflectPropertyBindings(c.Id,c.Name,"Camera movement","Movement",p,()=>c.Movement));
            all.AddRange(ReflectPropertyBindings(c.Id,c.Name,"Lens and focus","Optics",p,()=>c.Optics));
            all.AddRange(ReflectPropertyBindings(c.Id,c.Name,"Camera background","Reference",p,()=>c.Reference));
            foreach(string group in new[]{"Position","Rotation"})all.AddRange(BindVector(c.Id,c.Name,"Final corrections/"+group,"Correction."+group,p,()=>Array3(group=="Position"?c.PositionCorrection:c.RotationCorrection),v=>{if(group=="Position")c.PositionCorrection=Vector(v);else c.RotationCorrection=Vector(v);},group=="Position"?"m":"°"));
        }
        all.AddRange(ScenePropertyBindings());
        return all;
    }
    static readonly MethodInfo AnimationMemberClone=typeof(object).GetMethod("MemberwiseClone",BindingFlags.Instance|BindingFlags.NonPublic)!;
    static ObjectData ClonePropertyEvaluation(ObjectData source,bool path=false)
    {
        var result=(ObjectData)AnimationMemberClone.Invoke(source,null)!;
        if(path||source.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Path.")))result.Path=CloneAnimationState(source.Path);result.Appearance=CloneAnimationState(source.Appearance);
        result.Light=source.Light?.ValidatedCopy();result.Link=source.Link==null?null:CloneAnimationState(source.Link);
        return result;
    }
    AnimatedStateScope EvaluateEntryPropertyState(Entry entry,double time)
    {
        var scope=new AnimatedStateScope();var changes=StatesInForce().GetValueOrDefault(entry.Data.Id);if(changes==null&&!entry.Data.PropertyAnimation.Channels.Keys.Any(GeneralProperty))return scope;
        var original=entry.Data;entry.Data=ClonePropertyEvaluation(original,changes!=null);scope.Add(()=>entry.Data=original);
        var bindings=NonLegacyAnimationBindings();
        for(int i=0;i<bindings.Count;i++)
        {
            var b=bindings[i];
            if(b.TargetId!=entry.Data.Id||!GeneralProperty(b.Path))continue;
            if(b.Curve() is {Keys.Count:>0} curve)b.Apply?.Invoke(Math.Clamp(PropertyCurveRuntime.Evaluate(curve,time,b.Read()),b.Minimum,b.Maximum));
        }
        if(changes!=null)ApplyStateValues(entry.Data.Id,changes);
        return scope;
    }
    AnimatedStateScope EvaluatePropertyState(double time,bool visuals)
    {
        var scope=new AnimatedStateScope();bool previous=_propertyEvaluating;_propertyEvaluating=true;scope.Add(()=>_propertyEvaluating=previous);
        var states=StatesInForce();bool studio=states.ContainsKey("scene")&&StateValue("scene","Scene.StudioKeyEnabled")!=null;
        if(studio&&!_studioHeld){_studioKeyBase=StudioKeyBase;_studioHeld=true;}
        bool studioBase=_studioKeyBase;scope.Add(()=>_studioKeyBase=studioBase);
        if(states.Count==0&&_stateTouched.Count==0&&!_sceneAnimation.Channels.Any()&&!_entries.Any(e=>e.Data.PropertyAnimation.Channels.Keys.Any(GeneralProperty))&&!_cameras.Any(c=>c.PropertyAnimation.Channels.Keys.Any(GeneralProperty)))
        {if(visuals)_shownSceneSettings=null;if(visuals)foreach(var e in _entries){ShowEntry(e);ApplySceneLight(e);if(ObjectAppearanceNeedsUpdate(e))ApplyObjectAppearance(e);}return scope;}
        foreach(var e in _entries)
        {
            if(states.ContainsKey(e.Data.Id)||e.Data.PropertyAnimation.Channels.Keys.Any(GeneralProperty))
            {var original=e.Data;e.Data=ClonePropertyEvaluation(original,states.ContainsKey(original.Id));scope.Add(()=>e.Data=original);}
        }
        foreach(var c in _cameras)
        {
            if(c.PropertyAnimation.Channels.Any(x=>x.Value.Keys.Count>0&&GeneralProperty(x.Key)))
            {var tracking=c.Tracking;var movement=c.Movement;var reference=c.Reference;var optics=c.Optics;bool labels=c.ShowLabel;c.Tracking=CloneAnimationState(tracking);c.Movement=CloneAnimationState(movement);c.Reference=CloneAnimationState(reference);c.Optics=CloneAnimationState(optics);scope.Add(()=>{c.Tracking=tracking;c.Movement=movement;c.Reference=reference;c.Optics=optics;c.ShowLabel=labels;});}
        }
        var scene=_sceneSettings;if(states.ContainsKey("scene")||_sceneAnimation.Channels.Any(x=>x.Value.Keys.Count>0)){_sceneSettings=CloneAnimationState(scene);scope.Add(()=>_sceneSettings=scene);}
        if(visuals)_shownSceneSettings=ReferenceEquals(scene,_sceneSettings)?null:_sceneSettings;
        var bindings=NonLegacyAnimationBindings();
        for(int i=0;i<bindings.Count;i++)
        {
            var binding=bindings[i];
            if(!GeneralProperty(binding.Path))continue;
            if(binding.Curve() is {Keys.Count:>0} curve)binding.Apply?.Invoke(Math.Clamp(PropertyCurveRuntime.Evaluate(curve,time,binding.Read()),binding.Minimum,binding.Maximum));
        }
        foreach(var (target,changes) in states)ApplyStateValues(target,changes);
        if(visuals)
        {
            if(_studioHeld&&!studio){_studioHeld=false;if(!_sceneAnimation.Channels.ContainsKey("Scene.StudioKeyEnabled"))_lighting.DirectionalEnabled=studioBase;}
            if(_sceneAnimation.Channels.Count>0||states.ContainsKey("scene")||_stateTouched.Contains("scene"))ApplySceneSettings(_sceneSettings);
            foreach(var e in _entries)if(e.Variants!=null||states.ContainsKey(e.Data.Id))ShowModel(e,DecidingChange(e.Data.Id,"Model")?.ModelPath);
            foreach(var e in _entries){ShowEntry(e);ApplySceneLight(e);if(e.Data.PropertyAnimation.Channels.Count>0||states.ContainsKey(e.Data.Id)||_stateTouched.Contains(e.Data.Id)||ObjectAppearanceNeedsUpdate(e))ApplyObjectAppearance(e);}
            _stateTouched.Clear();_stateTouched.UnionWith(states.Keys);
        }
        return scope;
    }
    void ShowEntry(Entry e){e.Shown=IsEffectivelyVisible(e);e.Node.Visible=e.Shown&&e.Data.Appearance.Opacity>1e-6;}
    Vector3 AnimatedCameraVector(CameraEntry c,string group,double time,Vector3 fallback)
        =>PropertyVector(c.PropertyAnimation,"Transform."+group,time,fallback,group=="Position"?c.BasePosition:group=="Rotation"?c.BaseRotation:c.BaseScale);
    void ApplyCameraPropertyCorrections(CameraEntry c,double time)
    {
        c.Rig.GlobalPosition+=PropertyVector(c.PropertyAnimation,"Correction.Position",time,c.PositionCorrection);
        c.Rig.Quaternion=(c.Rig.Quaternion*Quaternion.FromEuler(PropertyVector(c.PropertyAnimation,"Correction.Rotation",time,c.RotationCorrection)*Mathf.Pi/180)).Normalized();
    }
}
