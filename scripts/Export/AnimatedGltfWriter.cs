using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace GoPrevis;

/// <summary>Adds one evaluated shot to the textured, rigged GLB produced by the scene exporter.</summary>
internal sealed partial class AnimatedGltfWriter : IDisposable
{
    const uint GlbMagic=0x46546c67, JsonChunk=0x4e4f534a, BinChunk=0x004e4942;
    readonly string _baseFile;
    readonly long _binOffset, _binSize;
    readonly JsonObject _doc, _shot;
    readonly JsonArray _nodes, _objects=new(), _visibility=new(), _properties=new();
    readonly Dictionary<string,List<int>> _namedNodes=new(StringComparer.Ordinal);
    readonly Dictionary<int,string> _displayNames=new();
    readonly AnimatedGltfSamples _samples=new();
    readonly int _fps, _frameCount;
    readonly double _duration;
    int _frame=-1;
    bool _complete;

    internal AnimatedGltfWriter(string baseGlb,int fps,double duration,int width,int height)
    {
        if(fps is <1 or >120 || !double.IsFinite(duration) || duration<=0 || duration>600 || width<=0 || height<=0)
            throw new ArgumentException("Invalid animated export range or resolution.");
        _fps=fps; _duration=duration; _frameCount=checked((int)Math.Ceiling(duration*fps-1e-8));
        if(_frameCount<1)throw new ArgumentException("The selected export range has no frames.");
        _baseFile=Path.GetFullPath(baseGlb);
        using var file=File.OpenRead(_baseFile);
        using var reader=new BinaryReader(file,Encoding.UTF8,true);
        if(reader.ReadUInt32()!=GlbMagic || reader.ReadUInt32()!=2 || reader.ReadUInt32()!=file.Length)
            throw new InvalidDataException("Expected a glTF 2.0 binary scene.");
        uint length=reader.ReadUInt32();
        if(reader.ReadUInt32()!=JsonChunk || length>256*1024*1024 || length>file.Length-file.Position)
            throw new InvalidDataException("Invalid GLB JSON chunk.");
        _doc=JsonNode.Parse(reader.ReadBytes((int)length))?.AsObject()??throw new InvalidDataException("Missing GLB scene.");
        if(file.Position<file.Length)
        {
            uint binSize=reader.ReadUInt32();
            if(reader.ReadUInt32()!=BinChunk || binSize!=file.Length-file.Position)throw new InvalidDataException("Invalid GLB binary chunk.");
            _binOffset=file.Position;
            var buffers=_doc["buffers"]?.AsArray();
            if(buffers?.Count!=1 || buffers[0]!["uri"]!=null)throw new InvalidDataException("Expected a packed scene buffer.");
            _binSize=buffers[0]!["byteLength"]!.GetValue<long>();
            if(_binSize<0 || _binSize>binSize || binSize-_binSize>3)throw new InvalidDataException("Invalid GLB buffer size.");
        }
        if(_doc["images"] is JsonArray images && images.Any(im=>im!["uri"]!=null))
            throw new InvalidDataException("The exported scene contains an external image.");
        _nodes=_doc["nodes"]?.AsArray()??throw new InvalidDataException("The exported scene has no nodes.");
        for(int i=0;i<_nodes.Count;i++)
        {
            var node=Node(i);string? name=(string?)node["name"];
            if(name!=null)
            {
                if(!_namedNodes.TryGetValue(name,out var list))_namedNodes[name]=list=new();
                list.Add(i);
            }
            ObjectField(node,"extras")["goprevisNode"]=i;
        }
        if(_doc["materials"] is JsonArray materials)
            for(int i=0;i<materials.Count;i++)ObjectField(materials[i]!.AsObject(),"extras")["goprevisMaterial"]=i;
        _shot=new JsonObject {["version"]=1,["fps"]=fps,["duration"]=duration,["width"]=width,["height"]=height,
            ["startFrame"]=1,["frameCount"]=_frameCount,["objects"]=_objects,["visibility"]=_visibility,["properties"]=_properties};
        ObjectField(_doc,"extras")["goprevis"]=_shot;
        _doc.Remove("animations");
    }

    static JsonObject ObjectField(JsonObject owner,string field)
    {
        if(owner[field] is JsonObject obj)return obj;
        var created=new JsonObject();
        if(owner[field]!=null)created["sourceExtras"]=owner[field]!.DeepClone();
        owner[field]=created;return created;
    }
    static JsonArray ArrayField(JsonObject owner,string field)
    {
        if(owner[field] is JsonArray arr)return arr;
        var created=new JsonArray();owner[field]=created;return created;
    }
    JsonObject Node(int index)=>index>=0&&index<_nodes.Count?_nodes[index]!.AsObject():throw new InvalidDataException("Invalid exported node index.");
    internal int FindNode(string uniqueExportName) =>
        _namedNodes.TryGetValue(uniqueExportName,out var match)&&match.Count==1?match[0]:
        throw new InvalidDataException("Missing or ambiguous exported node: "+uniqueExportName);
    internal int FindJoint(int skinnedMeshNode,string exportedBoneName)
    {
        int skin=Node(skinnedMeshNode)["skin"]?.GetValue<int>()??throw new InvalidDataException("Mesh has no exported skin.");
        var joints=_doc["skins"]![skin]!["joints"]!.AsArray();
        foreach(var joint in joints)
        {
            int index=(int)joint!;
            if((string?)Node(index)["name"]==exportedBoneName)return index;
        }
        throw new InvalidDataException("Joint was not exported in its skin: "+exportedBoneName);
    }

    internal void SetNodeDisplayName(int node,string name){_=Node(node);_displayNames[node]=name;}
    internal void RegisterObject(string objectId,string name,int node)
    {
        ObjectField(Node(node),"extras")["goprevisId"]=objectId;
        _objects.Add(new JsonObject {["id"]=objectId,["name"]=name,["node"]=node});
        SetNodeDisplayName(node,name);
    }
    internal void SetActiveCamera(int node)
    {
        if(Node(node)["camera"]==null)throw new InvalidDataException("The selected shot camera has no glTF camera.");
        _shot["activeCameraNode"]=node;
    }
    internal void BeginFrame(float time)
    {
        if(!float.IsFinite(time)||_complete||++_frame>=_frameCount||Math.Abs(time-_frame/(double)_fps)>.00008)
            throw new InvalidOperationException("Expected consecutive project frames beginning at zero.");
    }
    public void Dispose()=>_samples.Dispose();
}
