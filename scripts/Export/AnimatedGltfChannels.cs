using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Series=GoPrevis.AnimatedGltfSamples.Series;

namespace GoPrevis;

internal sealed partial class AnimatedGltfWriter
{
    readonly record struct Track(int Node,string Path,string? Pointer=null);
    readonly Dictionary<Track,Series> _tracks=new();
    readonly Dictionary<int,PoseTracks> _poses=new();
    readonly Dictionary<int,Series> _visible=new();
    readonly Dictionary<int,Series> _weights=new();
    readonly Dictionary<int,Series> _lenses=new();
    readonly Dictionary<int,(Series Color,Series Intensity,Series? Range)> _lights=new();
    readonly Dictionary<(int Node,int Surface),(int Index,Series Color)> _materials=new();
    sealed record PoseTracks(Series Position,Series Rotation,Series Scale);
    Series? _background,_brightness;
    Series Bind(Track track,int width,bool step=false)
    {
        if(!_tracks.TryGetValue(track,out var output))_tracks.Add(track,output=_samples.New(width,step));
        if(width!=output.Width||step!=output.Step)throw new InvalidDataException("Inconsistent animation property shape.");
        return output;
    }
    Series Pointer(string path,int width,bool step=false)=>Bind(new(-1,"pointer",path),width,step);
    static JsonArray ArrayOf(ReadOnlySpan<float> values)
    {
        var array=new JsonArray();foreach(float value in values)array.Add(value);return array;
    }
    internal void SetTransform(int node,Transform3D local)
    {
        if(!_poses.TryGetValue(node,out var pose))
        {
            _=Node(node);
            _poses.Add(node,pose=new(Bind(new(node,"translation"),3),Bind(new(node,"rotation"),4),Bind(new(node,"scale"),3)));
        }
        var b=local.Basis;
        Vector3 x=b.X,y=b.Y,z=b.Z;
        var scale=new Vector3(x.Length(),y.Length(),z.Length());
        // Keep a consistent reflection convention. At a zero scale use perpendicular axes so an
        // invisible or flattened node remains representable without introducing NaNs.
        if(b.Determinant()<0)scale.X=-scale.X;
        x=scale.X!=0?x/scale.X:Vector3.Zero;y=scale.Y!=0?y/scale.Y:Vector3.Zero;z=scale.Z!=0?z/scale.Z:Vector3.Zero;
        if(Math.Abs(x.Dot(y))>.002||Math.Abs(y.Dot(z))>.002||Math.Abs(z.Dot(x))>.002)
            throw new InvalidDataException("The evaluated local transform contains shear and cannot be stored as glTF TRS: "+(string?)Node(node)["name"]);
        if(x==Vector3.Zero)
            x=y!=Vector3.Zero&&z!=Vector3.Zero?y.Cross(z).Normalized():
                y!=Vector3.Zero?Perpendicular(y):z!=Vector3.Zero?Perpendicular(z):Vector3.Right;
        if(y==Vector3.Zero)y=z!=Vector3.Zero?z.Cross(x).Normalized():Perpendicular(x);
        if(z==Vector3.Zero)z=x.Cross(y).Normalized();
        var q=new Basis(x,y,z).Orthonormalized().GetRotationQuaternion().Normalized();
        pose.Position.Add(_frame,[local.Origin.X,local.Origin.Y,local.Origin.Z]);
        pose.Rotation.Add(_frame,[q.X,q.Y,q.Z,q.W],true);
        pose.Scale.Add(_frame,[scale.X,scale.Y,scale.Z]);
    }
    static Vector3 Perpendicular(Vector3 axis)=>axis.Cross(Math.Abs(axis.Dot(Vector3.Up))<.9?Vector3.Up:Vector3.Right).Normalized();

    internal void SetWeights(int node,ReadOnlySpan<float> values)
    {
        if(values.Length==0)return;
        if(!_weights.TryGetValue(node,out var samples))
        {
            int meshIndex=Node(node)["mesh"]?.GetValue<int>()??throw new InvalidDataException("Missing morph mesh.");
            var primitives=_doc["meshes"]![meshIndex]!["primitives"]!.AsArray();
            int count=values.Length;
            if(primitives.Count==0||primitives.Any(p=>(p!["targets"] as JsonArray)?.Count!=count))
                throw new InvalidDataException("glTF morph targets do not match the live mesh.");
            _weights.Add(node,samples=Bind(new(node,"weights"),count));
        }
        samples.Add(_frame,values);
    }
    internal void SetVisibility(int node,bool visible)
    {
        if(!_visible.TryGetValue(node,out var samples))
        {
            _=Node(node);
            _visible.Add(node,samples=_samples.New(1,true));
        }
        samples.Add(_frame,[visible?1f:0]);
    }
    /// <summary>Sensor and focus have no place in glTF; the Blender import reads them from the shot data.</summary>
    internal void SetOptics(int cameraNode,float sensorWidth,bool depthOfField,float aperture,float focusDistance,Vector2 shift)
    {
        if(_shot["optics"] is not JsonObject cameras)_shot["optics"]=cameras=new JsonObject();
        string key=(Node(cameraNode)["camera"]?.GetValue<int>()??throw new InvalidDataException("Missing glTF camera.")).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if(cameras[key] is not JsonArray frames)cameras[key]=frames=new JsonArray();
        var state=new JsonArray(sensorWidth,depthOfField?1:0,aperture,focusDistance,shift.X,shift.Y);
        if(frames.Count==0||frames[^1]!["state"]!.ToJsonString()!=state.ToJsonString())frames.Add(new JsonObject{["frame"]=_frame+1,["state"]=state});
    }
    internal void SetLens(int cameraNode,float verticalFovRadians)
    {
        if(!float.IsFinite(verticalFovRadians)||verticalFovRadians<=0||verticalFovRadians>=Math.PI)
            throw new InvalidDataException("The exported camera has an invalid field of view.");
        if(!_lenses.TryGetValue(cameraNode,out var samples))
        {
            int i=Node(cameraNode)["camera"]?.GetValue<int>()??throw new InvalidDataException("Missing glTF camera.");
            _lenses.Add(cameraNode,samples=Pointer($"/cameras/{i}/perspective/yfov",1));
        }
        samples.Add(_frame,[verticalFovRadians]);
    }
    int LightIndex(int node)=>Node(node)["extensions"]?["KHR_lights_punctual"]?["light"]?.GetValue<int>()
        ??throw new InvalidDataException("Missing glTF punctual light on "+(string?)Node(node)["name"]);
    internal float ReadLightIntensity(int node)=>_doc["extensions"]!["KHR_lights_punctual"]!["lights"]![LightIndex(node)]!["intensity"]?.GetValue<float>()??1;
    internal void SetLight(int lightNode,Color linearRgb,float intensity,float range)
    {
        if(!_lights.TryGetValue(lightNode,out var target))
        {
            int i=LightIndex(lightNode);var light=_doc["extensions"]!["KHR_lights_punctual"]!["lights"]![i]!;
            string prefix=$"/extensions/KHR_lights_punctual/lights/{i}/";
            target=(Pointer(prefix+"color",3),Pointer(prefix+"intensity",1),(string?)light["type"]=="directional"?null:Pointer(prefix+"range",1));
            _lights.Add(lightNode,target);
        }
        target.Color.Add(_frame,[Math.Clamp(linearRgb.R,0,1),Math.Clamp(linearRgb.G,0,1),Math.Clamp(linearRgb.B,0,1)]);
        target.Intensity.Add(_frame,[Math.Max(0,intensity)]);
        if(target.Range!=null)target.Range.Add(_frame,[Math.Max(.00001f,range)]);
    }
    internal void SetMaterialColor(int meshNode,int surfaceIndex,Color linearRgba)
    {
        if(!_materials.TryGetValue((meshNode,surfaceIndex),out var target))
        {
            int mesh=(int)Node(meshNode)["mesh"]!;
            int index=_doc["meshes"]![mesh]!["primitives"]![surfaceIndex]!["material"]?.GetValue<int>()
                ??throw new InvalidDataException("The staged surface is missing a material.");
            ObjectField(_doc["materials"]![index]!.AsObject(),"pbrMetallicRoughness");
            target=(index,Pointer($"/materials/{index}/pbrMetallicRoughness/baseColorFactor",4));
            _materials.Add((meshNode,surfaceIndex),target);
        }
        target.Color.Add(_frame,[Math.Clamp(linearRgba.R,0,1),Math.Clamp(linearRgba.G,0,1),
            Math.Clamp(linearRgba.B,0,1),Math.Clamp(linearRgba.A,0,1)]);
        if(linearRgba.A<.99999f)_doc["materials"]![target.Index]!["alphaMode"]="BLEND";
    }
    internal void SetEnvironment(Color linearRgb,float brightness)
    {
        if(_background==null)
        {
            _shot["environment"]=new JsonObject();
            _background=Pointer("/extras/goprevis/environment/background",4);
            _brightness=Pointer("/extras/goprevis/environment/brightness",1);
        }
        _background.Add(_frame,[linearRgb.R,linearRgb.G,linearRgb.B,linearRgb.A]);
        _brightness!.Add(_frame,[brightness]);
    }
    internal void SetPointer(string path,ReadOnlySpan<float> values,bool step=false)
    {
        if(values.Length is <1 or >4)throw new ArgumentException("A property needs 1–4 components.");
        Pointer(path,values.Length,step).Add(_frame,values);
    }
}
