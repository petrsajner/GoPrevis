using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GoPrevis;

/// <summary>An authored, editable action, independent of a scene object's identity.</summary>
public sealed class SavedAnimationPreset
{
    public int Version {get;set;}=1;
    public string Id {get;set;}="animation-"+Guid.NewGuid().ToString("N");
    public string Name {get;set;}="My animation";
    public string TargetKind {get;set;}="Object";
    public string RigKind {get;set;}="None";
    public string ActorFamily {get;set;}="";
    public string? LibraryModelId {get;set;}
    public string? ModelPath {get;set;}
    public int SourceFps {get;set;}=24;
    public double SourceStart {get;set;}
    public double Duration {get;set;}=1;
    public float[] AnchorPosition {get;set;}=new float[3];
    public Dictionary<string,string> TargetNames {get;set;}=new(StringComparer.Ordinal);
    public ObjectData? Object {get;set;}
    public CameraTrackData? Camera {get;set;}
}

/// <summary>Atomic user-library files. Shared source assets outlive preset deletion and applied projects.</summary>
public static class SavedAnimationLibrary
{
    public static string StoragePath=>ProjectSettings.GlobalizePath("user://library/animations");
    static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    public static T Copy<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    static string FilePath(string id,string? root=null)
    {
        if(!Regex.IsMatch(id??"","^animation-[a-fA-F0-9]{32}$"))throw new InvalidDataException("The saved animation ID is invalid.");
        return Path.Combine(root??StoragePath,id+".json");
    }
    public static string ValidName(string name)
    {
        name=(name??"").Trim();if(name.Length is <1 or >120||name.Any(char.IsControl))throw new InvalidDataException("Enter an animation name of 1–120 characters.");return name;
    }
    public static IReadOnlyList<SavedAnimationPreset> Load(string? root=null)
    {
        root??=StoragePath;if(!Directory.Exists(root))return Array.Empty<SavedAnimationPreset>();var result=new List<SavedAnimationPreset>();
        foreach(string file in Directory.EnumerateFiles(root,"animation-*.json").Order())
        {
            try{var item=Read(file,root);if(Path.GetFileNameWithoutExtension(file)==item.Id)result.Add(item);}
            catch(Exception e)when(e is IOException or JsonException or ArgumentException or InvalidDataException or UnauthorizedAccessException)
            {GD.Print("SAVED_ANIMATION_SKIPPED "+Path.GetFileName(file));}
        }
        return result;
    }
    public static SavedAnimationPreset? Find(string id,string? root=null)
    {root??=StoragePath;string file=FilePath(id,root);return File.Exists(file)?Read(file,root):null;}
    static SavedAnimationPreset Read(string file,string root)
    {
        if(new FileInfo(file).Length>16*1024*1024)throw new InvalidDataException("The animation preset is too large.");
        var value=JsonSerializer.Deserialize<SavedAnimationPreset>(File.ReadAllText(file))??throw new InvalidDataException("The animation preset is empty.");Validate(value);
        if(Path.GetFileNameWithoutExtension(file)!=value.Id)throw new InvalidDataException("The animation file identity does not match its contents.");
        if(value.Object!=null)foreach(var clip in value.Object.MotionClips.Where(c=>!string.IsNullOrWhiteSpace(c.MotionPath)))
        {
            if(Path.IsPathRooted(clip.MotionPath))continue;
            string full=Path.GetFullPath(Path.Combine(root,clip.MotionPath)),sources=Path.GetFullPath(Path.Combine(root,"sources"))+Path.DirectorySeparatorChar;
            if(!full.StartsWith(sources,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)||!full.EndsWith(".bvh",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("The animation source path is invalid.");
            clip.MotionPath=full;
        }
        return value;
    }
    public static void Save(SavedAnimationPreset preset,string? root=null)
    {
        root??=StoragePath;var value=Copy(preset);value.Name=ValidName(value.Name);Validate(value);string file=FilePath(value.Id,root);Directory.CreateDirectory(root);
        if(value.Object!=null)foreach(var clip in value.Object.MotionClips.Where(c=>string.IsNullOrEmpty(c.SourceAnimation)&&!string.IsNullOrWhiteSpace(c.MotionPath)))
        {
            string original=Path.IsPathRooted(clip.MotionPath)?clip.MotionPath:Path.Combine(root,clip.MotionPath);
            if(!File.Exists(original))throw new FileNotFoundException("The motion source must be available before saving the animation.",original);
            using var input=File.OpenRead(original);if(input.Length>256*1024*1024)throw new InvalidDataException("The motion source is too large.");
            string hash=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(),directory=Path.Combine(root,"sources"),target=Path.Combine(directory,hash+".bvh");Directory.CreateDirectory(directory);
            if(!File.Exists(target)){string temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.Copy(original,temporary);File.Move(temporary,target,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}}
            clip.MotionPath="sources/"+hash+".bvh";
        }
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(value,Json));File.Move(temp,file,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static void Rename(string id,string name,string? root=null)
    {var item=Find(id,root)??throw new FileNotFoundException("The saved animation no longer exists.");item.Name=ValidName(name);Save(item,root);}
    public static void Delete(string id,string? root=null)
    {
        string path=FilePath(id,root);if(File.Exists(path))File.Delete(path);
        string thumbnail=Path.ChangeExtension(path,".png");if(File.Exists(thumbnail))File.Delete(thumbnail);
        // sources/ is content-addressed and intentionally retained: applied projects
        // can still reference it until their next ordinary self-contained Save.
    }
    public static void Validate(SavedAnimationPreset item)
    {
        try{ValidateComplete(item);}
        catch(NullReferenceException error){throw new InvalidDataException("The animation preset contains incomplete data.",error);}
    }
    static void ValidateComplete(SavedAnimationPreset item)
    {
        _=FilePath(item.Id);_=ValidName(item.Name);
        if(item.TargetNames==null)throw new InvalidDataException("The animation target list is invalid.");
        if(item.Version!=1||item.TargetKind is not("Object" or "Camera")||item.RigKind is not("None" or "Human" or "Native")||item.SourceFps is <1 or >120||!double.IsFinite(item.SourceStart)||item.SourceStart<0||item.SourceStart>600||!double.IsFinite(item.Duration)||item.Duration<=0||item.Duration>600)throw new InvalidDataException("Unsupported animation preset format or timing.");
        if(item.TargetKind=="Object"?(item.Object==null||item.Camera!=null):(item.Camera==null||item.Object!=null))throw new InvalidDataException("The animation preset target data is invalid.");
        V(item.AnchorPosition,3);int count=0;
        void Time(double t){if(!double.IsFinite(t)||t<0||t>item.Duration+.000001)throw new InvalidDataException("Animation key times must fit within the saved action's duration.");if(++count>100000)throw new InvalidDataException("The animation has too many keys.");}
        void Properties(PropertyAnimationData p)
        {
            if(p?.Channels==null||p.Channels.Count>4096)throw new InvalidDataException("The animation property list is invalid.");
            foreach(var pair in p.Channels)
            {
                if(string.IsNullOrWhiteSpace(pair.Key)||pair.Key.Length>500||pair.Value?.Keys==null)throw new InvalidDataException("The animation property path is invalid.");
                foreach(var key in pair.Value.Keys){Time(key.Time);if(!double.IsFinite(key.Value)||Math.Abs(key.Value)>1e9||!double.IsFinite(key.InSlope)||!double.IsFinite(key.OutSlope)||!double.IsFinite(key.InWeight)||!double.IsFinite(key.OutWeight)||key.InWeight<0||key.InWeight>1||key.OutWeight<0||key.OutWeight>1)throw new InvalidDataException("An animation curve has an invalid value or tangent.");if(pair.Key is "Path.Start" or "Movement.Start" or "Movement.Path.Start" or "Movement.AimPath.Start")if(key.Value<0||key.Value>item.Duration+.000001)throw new InvalidDataException("Animated start values must fit within the saved action's duration.");}
            }
        }
        void Transform(TransformAnimationData t){foreach(var k in t.Position.Concat(t.Rotation).Concat(t.Scale)){Time(k.Time);V(k.Value,3);}}
        void PathData(ActorPathData p)
        {
            if(p.Points==null||p.PointTimes==null||p.Points.Count>256||!double.IsFinite(p.Start)||p.Start<0||p.Start>600||!double.IsFinite(p.Duration)||p.Duration<=0||p.Duration>600)throw new InvalidDataException("The animation path is invalid.");
            foreach(var point in p.Points)V(point,3);double previous=-1;
            if(p.PointTimes.Count!=0&&p.PointTimes.Count!=p.Points.Count)throw new InvalidDataException("The animation path arrival times are invalid.");
            foreach(double t in p.PointTimes){if(!double.IsFinite(t)||t<0||t<=previous||t>600)throw new InvalidDataException("Path arrival times must strictly increase.");previous=t;}
        }
        void Controller(PropertyAnimationData properties,string prefix,double start,double duration)
        {
            double maxStart=properties.Channels.TryGetValue(prefix+".Start",out var starts)&&PropertyCurveRuntime.HasKeys(starts)?Math.Max(start,starts.Keys.Max(k=>k.Value)):start;
            double maxDuration=properties.Channels.TryGetValue(prefix+".Duration",out var durations)&&PropertyCurveRuntime.HasKeys(durations)?Math.Max(duration,durations.Keys.Max(k=>k.Value)):duration;
            if(maxStart+maxDuration>item.Duration+.000001)throw new InvalidDataException("The saved action does not include its complete path or camera movement.");
        }
        if(item.Object is {} o)
        {
            V(o.Position,3);V(o.Rotation,3);V(o.Scale,3);V(o.PathOffset,3);Properties(o.PropertyAnimation);Transform(o.TransformAnimation);PathData(o.Path);
            if(o.Path.Points.Count>=2&&(o.Path.Enabled||o.PropertyAnimation.Channels.Keys.Any(k=>k.StartsWith("Path.",StringComparison.Ordinal))))Controller(o.PropertyAnimation,"Path",o.Path.Start,Math.Max(o.Path.Duration,o.Path.PointTimes.DefaultIfEmpty(0).Max()));
            foreach(var k in o.PoseCorrections.Root){Time(k.Time);V(k.Value,3);}foreach(var keys in o.PoseCorrections.Bones.Values)foreach(var k in keys){Time(k.Time);V(k.Rotation,4);if(!PoseCorrectionRuntime.ValidRotation(k))throw new InvalidDataException("An animation pose rotation is invalid.");}
            if(o.MotionClips.Count>1000)throw new InvalidDataException("The animation has too many motion clips.");
            foreach(var c in o.MotionClips){Time(c.Start);if(!double.IsFinite(c.Duration)||c.Duration<=0||c.Start+c.Duration>item.Duration+.000001||!double.IsFinite(c.SourceOffset)||c.SourceOffset<0||!double.IsFinite(c.Speed)||c.Speed<=0||!double.IsFinite(c.BlendIn)||c.BlendIn<0||!float.IsFinite(c.SourceScale)||c.SourceScale<=0)throw new InvalidDataException("A saved motion has invalid source or timing settings.");Properties(c.PropertyAnimation);}
        }
        if(item.Camera is {} camera)
        {
            V(camera.Position,3);V(camera.Rotation,3);V(camera.Scale,3);Properties(camera.PropertyAnimation);Transform(camera.TransformAnimation);_=camera.Movement.ValidatedCopy();_=camera.Tracking.ValidatedCopy();
            foreach(var k in camera.LensKeys){Time(k.Time);if(!float.IsFinite(k.Value)||k.Value<8||k.Value>300)throw new InvalidDataException("The animation lens key is invalid.");}
            foreach(var k in camera.Keys){Time(k.Time);V(k.Position,3);V(k.Quaternion,4);}
            PathData(camera.Movement.Path);PathData(camera.Movement.AimPath);
            bool active=camera.Movement.Mode!="None"||camera.PropertyAnimation.Channels.TryGetValue("Movement.Mode",out var modes)&&PropertyCurveRuntime.HasKeys(modes)&&modes.Keys.Any(k=>k.Value>=.5);
            if(active)
            {
                Controller(camera.PropertyAnimation,"Movement",camera.Movement.Start,camera.Movement.Duration);
                if(camera.Movement.Path.Points.Count>=2)Controller(camera.PropertyAnimation,"Movement.Path",camera.Movement.Path.Start,Math.Max(camera.Movement.Path.Duration,camera.Movement.Path.PointTimes.DefaultIfEmpty(0).Max()));
                if(camera.Movement.AimPathEnabled)Controller(camera.PropertyAnimation,"Movement.AimPath",camera.Movement.AimPath.Start,Math.Max(camera.Movement.AimPath.Duration,camera.Movement.AimPath.PointTimes.DefaultIfEmpty(0).Max()));
            }
        }
    }
    static void V(float[]? value,int size)
    {if(value?.Length!=size||value.Any(v=>!float.IsFinite(v)||Math.Abs(v)>1e7))throw new InvalidDataException("Animation transforms must contain finite values.");}
}
