using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Series=GoPrevis.AnimatedGltfSamples.Series;

namespace GoPrevis;

internal sealed partial class AnimatedGltfWriter
{
    readonly JsonArray _channels=new(), _samplers=new();
    readonly Dictionary<int,int> _fullTimeAccessors=new();

    internal void Complete(string destination,CancellationToken cancellation=default)
    {
        if(_complete||_frame!=_frameCount-1)throw new InvalidOperationException("All shot frames must be sampled before writing.");
        _complete=true;
        string path=Path.GetFullPath(destination);
        bool isJson=Path.GetExtension(path).Equals(".gltf",StringComparison.OrdinalIgnoreCase);
        if(!isJson&&!Path.GetExtension(path).Equals(".glb",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected an animated .glb or .gltf destination.");
        string directory=Path.GetDirectoryName(path)!;Directory.CreateDirectory(directory);
        string temporary=Path.Combine(directory,".goprevis-"+Guid.NewGuid().ToString("N")+".tmp");
        string binaryName=Path.Combine(Path.GetTempPath(),"goprevis-animation-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var bin=new FileStream(binaryName,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072,FileOptions.DeleteOnClose);
            using(var source=File.OpenRead(_baseFile))
            {
                source.Position=_binOffset;
                CopyRange(source,bin,_binSize,cancellation);
            }
            foreach(var pair in _tracks)
            {
                cancellation.ThrowIfCancellationRequested();
                var samples=pair.Value;var track=pair.Key;samples.Finish(_frameCount);
                JsonNode initial=samples.Width==1&&track.Pointer!=null?JsonValue.Create(samples.First[0])!:ArrayOf(samples.First);
                if(track.Pointer!=null)SetPointerBase(track.Pointer,initial);
                else
                {
                    var node=Node(track.Node);if(track.Path!="weights")node.Remove("matrix");
                    node[track.Path]=initial;
                }
                if(samples.Count>0)WriteTrack(bin,track,samples,false,cancellation);
            }
            foreach(var pair in _visible)
            {
                cancellation.ThrowIfCancellationRequested();int nodeIndex=pair.Key;
                var samples=pair.Value;samples.Finish(_frameCount);
                if(samples.Count==0 && samples.First[0]>0)continue;
                UseExtension("KHR_node_visibility");
                var extension=ObjectField(ObjectField(Node(nodeIndex),"extensions"),"KHR_node_visibility");
                extension["visible"]=samples.First[0]>0;
                var frames=new JsonArray();var values=new JsonArray();
                if(samples.Count==0){frames.Add(0);values.Add(samples.First[0]>0);}
                else
                {
                    samples.Visit((frame,row)=>{if(frame<_frameCount){frames.Add(frame);values.Add(row[0]>0);}});
                    WriteTrack(bin,new(-1,"pointer",$"/nodes/{nodeIndex}/extensions/KHR_node_visibility/visible"),samples,true,cancellation);
                }
                _visibility.Add(new JsonObject{["node"]=nodeIndex,["frames"]=frames,["values"]=values});
            }
            foreach(var (n,name) in _displayNames)Node(n)["name"]=name;
            if(_channels.Count>0)_doc["animations"]=new JsonArray(new JsonObject{
                ["name"]="GoPrevis Shot",["channels"]=_channels,["samplers"]=_samplers});
            if(bin.Length>0)_doc["buffers"]=new JsonArray(new JsonObject{["byteLength"]=bin.Length});
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072))
            {
                bin.Position=0;
                if(isJson)WriteJson(output,bin,cancellation);
                else WriteBinary(output,bin,cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary,path,true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    static void CopyRange(Stream source,Stream target,long size,CancellationToken token)
    {
        byte[] buffer=new byte[131072];
        while(size>0)
        {
            token.ThrowIfCancellationRequested();
            int n=source.Read(buffer,0,(int)Math.Min(size,buffer.Length));if(n==0)throw new EndOfStreamException();
            target.Write(buffer,0,n);size-=n;
        }
    }

    static void Align(Stream stream,byte value=0)
    {while((stream.Position&3)!=0)stream.WriteByte(value);}
    void UseExtension(string name)
    {
        var used=ArrayField(_doc,"extensionsUsed");
        if(!used.Any(n=>(string?)n==name))used.Add(name);
    }
    void SetPointerBase(string pointer, JsonNode initial)
    {
        string[] segments=pointer.Split('/');
        if(segments.Length<3||segments[0]!="")throw new InvalidDataException("Invalid glTF property pointer.");
        JsonNode? owner=_doc;
        foreach(string part in segments.Skip(1).SkipLast(1))
            owner=owner is JsonArray a && int.TryParse(part,out int i)&&i>=0&&i<a.Count?a[i]:owner is JsonObject o?o[part]:null;
        if(owner is not JsonObject target)throw new InvalidDataException("Missing glTF property for "+pointer);
        target[segments[^1]]=initial;
    }
    int Accessor(Stream bin,long offset,int components,int count,int componentType,float? min=null,float? max=null)
    {
        var views=ArrayField(_doc,"bufferViews");var accessors=ArrayField(_doc,"accessors");
        views.Add(new JsonObject{["buffer"]=0,["byteOffset"]=offset,["byteLength"]=bin.Position-offset});
        var acc=new JsonObject{["bufferView"]=views.Count-1,["componentType"]=componentType,["count"]=count,
            ["type"]=components==1?"SCALAR":"VEC"+components};
        if(min.HasValue){acc["min"]=new JsonArray(JsonValue.Create(min.Value));acc["max"]=new JsonArray(JsonValue.Create(max!.Value));}
        accessors.Add(acc);return accessors.Count-1;
    }
    int TimeAccessor(Stream bin,Series samples,CancellationToken token)
    {
        bool all=samples.Count==_frameCount+1;
        if(all && _fullTimeAccessors.TryGetValue(_frameCount,out var index))return index;
        Align(bin);long offset=bin.Position;
        samples.Visit((frame,_)=>{
            if((frame&1023)==0)token.ThrowIfCancellationRequested();
            float t=(float)(frame==_frameCount?_duration:frame/(double)_fps);
            bin.Write(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref t,1)));
        });
        int result=Accessor(bin,offset,1,samples.Count,5126,0,(float)_duration);
        if(all)_fullTimeAccessors[_frameCount]=result;
        return result;
    }
    void WriteTrack(Stream bin,Track track,Series samples,bool boolean,CancellationToken token)
    {
        int input=TimeAccessor(bin,samples,token);Align(bin);long offset=bin.Position;
        samples.Visit((frame,values)=>{
            if((frame&1023)==0)token.ThrowIfCancellationRequested();
            if(boolean)bin.WriteByte(values[0]>0?(byte)1:(byte)0);
            else bin.Write(MemoryMarshal.AsBytes(values));
        });
        bool weights=track.Path=="weights";int output=Accessor(bin,offset,weights?1:samples.Width,
            checked(samples.Count*(weights?samples.Width:1)),boolean?5121:5126);
        if(bin.Length>uint.MaxValue-16)throw new IOException("The baked animation exceeds the glTF 2.0 single-buffer limit.");
        string interpolation=samples.Step?"STEP":"LINEAR";
        var target=new JsonObject{["path"]=track.Path};
        if(track.Pointer!=null)
        {
            UseExtension("KHR_animation_pointer");
            target["extensions"]=new JsonObject{["KHR_animation_pointer"]=new JsonObject{["pointer"]=track.Pointer}};
            if(!boolean)_properties.Add(new JsonObject{["pointer"]=track.Pointer,["timesAccessor"]=input,
                ["valuesAccessor"]=output,["interpolation"]=interpolation});
        }
        else target["node"]=track.Node;
        _channels.Add(new JsonObject{["sampler"]=_samplers.Count,["target"]=target});
        _samplers.Add(new JsonObject{["input"]=input,["output"]=output,["interpolation"]=interpolation});
    }
    void WriteBinary(Stream output,Stream bin,CancellationToken token)
    {
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(_doc);
        long jsonLength=((long)json.Length+3)&~3L,binLength=(bin.Length+3)&~3L;
        long total=20+jsonLength+(binLength>0?8+binLength:0);
        if(total>uint.MaxValue)throw new IOException("The animated scene exceeds the GLB maximum file size.");
        using var w=new BinaryWriter(output,Encoding.UTF8,true);
        w.Write(GlbMagic);w.Write(2u);w.Write((uint)total);
        w.Write((uint)jsonLength);w.Write(JsonChunk);w.Write(json);Align(output,32);
        if(binLength>0){w.Write((uint)binLength);w.Write(BinChunk);CopyRange(bin,output,bin.Length,token);Align(output);}
    }
    void WriteJson(Stream output,Stream bin,CancellationToken token)
    {
        if(bin.Length==0){JsonSerializer.Serialize(output,_doc);return;}
        // A streamed data URI allows a single, portable JSON .gltf without allocating a second
        // copy of its entire geometry and texture buffer as a managed UTF-16 string.
        string placeholder="goprevis_buffer_"+Guid.NewGuid().ToString("N");
        _doc["buffers"]![0]!["uri"]=placeholder;
        string json=_doc.ToJsonString();int at=json.IndexOf(placeholder,StringComparison.Ordinal);
        output.Write(Encoding.UTF8.GetBytes(json[..at]));output.Write("data:application/octet-stream;base64,"u8);
        using(var transform=new ToBase64Transform())
        using(var encoding=new CryptoStream(output,transform,CryptoStreamMode.Write,true))
            CopyRange(bin,encoding,bin.Length,token);
        output.Write(Encoding.UTF8.GetBytes(json[(at+placeholder.Length)..]));
    }
}
