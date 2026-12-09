using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace GoPrevis;

public partial class GoPrevisApp
{
    JsonObject McpEdit(JsonObject args,CancellationToken token)
    {
        if(McpText(args,"expectedRevision")!=McpDocumentRevision())
            throw new InvalidOperationException("The scene changed. Call get_scene before retrying.");
        if(args["operations"] is not JsonArray {Count: >=1} operations)
            throw new ArgumentException("Provide at least one operation.");
        var before=Snapshot();
        var staged=AiClone(before);
        var propertyOps=new List<(string Kind,string Id,JsonObject Args)>();
        bool structural=false;
        foreach(var node in operations)
        {
            token.ThrowIfCancellationRequested();
            var op=node as JsonObject ?? throw new ArgumentException("Each operation must be an object.");
            string kind=McpText(op,"op"),id=McpId(op);
            GoPrevis.Mcp.EditorToolCatalog.ValidateEdit(op,kind);
            if(kind is "key_property" or "set_property")
            {
                propertyOps.Add((kind,id,op));
                continue;
            }
            if(propertyOps.Count!=0)throw new ArgumentException("Put structural operations before property writes in the batch.");
            StageMcpOperation(staged,kind,id,op);
            structural=true;
        }
        double oldTime=_time;
        bool playing=_playing;
        string? selectedObject=_selected?.Data.Id,selectedCamera=_selectedCamera?.Id;
        bool touched=false;
        try
        {
            StopHistoryPlayback();
            if(structural)
            {
                touched=true;
                // Same document, same project: models whose construction inputs are unchanged stay loaded, as in Undo.
                Restore(staged,"",true);
                RestoreInteractionSelection(selectedObject,selectedCamera);
                SetTime(oldTime);
            }
            foreach(var (kind,id,op) in propertyOps)
            {
                token.ThrowIfCancellationRequested();
                string path=McpText(op,"path");
                var b=AnimationBindings(id).FirstOrDefault(p=>p.Path==path)
                    ?? throw new ArgumentException("Unknown property on "+id+": "+path+". Use get_properties.");
                double value=McpNumber(op,"value");
                if(value<b.Minimum||value>b.Maximum||b.Discrete&&value!=Math.Round(value))
                    throw new ArgumentException("The value is outside the supported range for "+path+".");
                double time=kind=="key_property"?McpNumber(op,"time"):oldTime;
                AiTime(time,_duration,"Key time");
                string easing=op["easing"]?.GetValue<string>()??"Linear";
                if(easing is not ("Linear" or "Bezier" or "Hold" or "Ease in/out" or "Stop" or "Auto" or "Flat"))
                    throw new ArgumentException("Unknown key interpolation: "+easing);
                touched=true;
                if(kind=="key_property"||_autoKey||b.Curve()?.Keys.Count>0)
                {
                    var curve=b.EnsureCurve();
                    var key=PropertyCurveRuntime.Upsert(curve,time,value);
                    if(kind=="key_property")PropertyCurveRuntime.ApplyPreset(curve,key.Id,b.Discrete?"Hold":easing);
                }
                else if(b.Apply!=null)b.Apply(value);
                else throw new ArgumentException("This property does not support a base-value edit.");
            }
            _propertyEditBefore=null;
            SetTime(oldTime);
            token.ThrowIfCancellationRequested();
            RefreshAnimatedProperties();
            RefreshSequenceInspector();
            RefreshTimelineSize();
            RefreshProjectDirtyState();
        }
        catch
        {
            if(touched)
            {
                _propertyEditBefore=null;
                Restore(before,"",true);
                RestoreInteractionSelection(selectedObject,selectedCamera);
                SetTime(oldTime);
                RefreshProjectDirtyState();
            }
            SetPlaying(playing);
            throw;
        }
        PushUndoSnapshot(before);
        _lastMcpUndoRevision=McpContentRevision();
        Status($"MCP applied {operations.Count} operations. Ctrl+Z restores the previous scene.");
        return McpResult(new {changes=operations.Count,revision=McpDocumentRevision(),selectedId=McpSelection});
    }

    void StageMcpOperation(ProjectData doc,string kind,string id,JsonObject op)
    {
        var item=doc.Objects.FirstOrDefault(e=>e.Id==id);
        var camera=doc.Cameras.FirstOrDefault(c=>c.Id==id);
        bool creating=kind is "add_object" or "import_glb" or "add_camera" or "copy_geometry" or "extrude_profile" or "create_mesh";
        if(creating)
        {
            AiId(id);
            if(id is "scene" or "selected" || item!=null || camera!=null)
                throw new ArgumentException("Choose a new, unique ID for "+kind+".");
        }
        float[] VectorArg(string key) => op[key]?.Deserialize<float[]>()??Array.Empty<float>();
        string label=op["name"]?.GetValue<string>()??id;
        var plan=new AiScenePlan();
        switch(kind)
        {
            case "set_shot":
                if(id!="scene")throw new ArgumentException("Use id='scene' for shot settings.");
                if(op.ContainsKey("width")!=op.ContainsKey("height"))throw new ArgumentException("Provide both width and height for the shot.");
                plan.Duration=op.ContainsKey("duration")?McpNumber(op,"duration"):0;
                plan.Fps=op["fps"]?.GetValue<int>()??0;
                plan.Width=op["width"]?.GetValue<int>()??0;
                plan.Height=op["height"]?.GetValue<int>()??0;
                if(op.ContainsKey("duration") && plan.Duration<=0 || op.ContainsKey("fps") && plan.Fps<=0 ||
                    op.ContainsKey("width") && (plan.Width<=0 || plan.Height<=0))
                    throw new ArgumentException("Explicit shot dimensions, FPS and duration must be positive.");
                break;
            case "remove_item":
                if(camera!=null && doc.Cameras.Count==1)throw new ArgumentException("The shot needs a camera. Add a replacement before removing this one.");
                plan.RemoveIds.Add(id);
                break;
            case "add_object":
                plan.Objects.Add(new AiObject {Id=id,Name=label,AssetId=McpText(op,"assetId"),Position=VectorArg("position"),
                    Rotation=VectorArg("rotation"),Scale=VectorArg("scale")});
                break;
            case "copy_geometry":
                plan.Objects.Add(new AiObject {Id=id,Name=label,SourceObjectId=McpText(op,"sourceObjectId"),
                    SourcePart=op["sourcePart"]?.GetValue<string>()??"",Position=VectorArg("position"),
                    Rotation=VectorArg("rotation"),Scale=VectorArg("scale")});
                break;
            case "extrude_profile":
                plan.Objects.Add(new AiObject {Id=id,Name=label,
                    Profile=op["profile"]?.Deserialize<AiExtrusionProfile>(AiDirectorClient.Json) ?? throw new ArgumentException("Provide an extrusion profile."),
                    Position=VectorArg("position"),Rotation=VectorArg("rotation"),Scale=VectorArg("scale"),Color=VectorArg("color")});
                break;
            case "create_mesh":
                plan.Objects.Add(new AiObject {Id=id,Name=label,
                    Geometry=op["geometry"]?.Deserialize<AiMeshGeometry>(AiDirectorClient.Json) ?? throw new ArgumentException("Provide mesh geometry."),
                    Position=VectorArg("position"),Rotation=VectorArg("rotation"),Scale=VectorArg("scale"),Color=VectorArg("color")});
                break;
            case "import_glb":
                string file=FindMcpModel(McpText(op,"file"));
                var pos=VectorArg("position");var rotation=VectorArg("rotation");var scale=VectorArg("scale");
                AiVector(pos,"Position");AiVector(rotation,"Rotation");AiVector(scale,"Scale",scale:true);
                doc.Objects.Add(new ObjectData {Id=id,Name=label,Kind="imported",ModelPath=file,ModelAnimation="",
                    Position=pos.Length==0?new float[3]:pos,Rotation=rotation.Length==0?new float[3]:rotation,
                    Scale=scale.Length==0?new[]{1f,1f,1f}:scale});
                return;
            case "set_path":
                if(item==null)throw new ArgumentException("Unknown path target: "+id);
                plan.Objects.Add(new AiObject {Id=id,ReplacePath=true,Path=McpPoints(op,"points"),
                    OrientToPath=op["orientToPath"]?.GetValue<bool>()??true,PathTiming=op["timing"]?.GetValue<string>()??"Smooth authored"});
                break;
            case "add_motion":
                if(item==null)throw new ArgumentException("Unknown motion target: "+id);
                var motion=new AiMotion {MotionId=McpText(op,"motionId"),Start=McpNumber(op,"start"),Duration=McpNumber(op,"duration"),
                    Speed=op["speed"]?.GetValue<double>()??1,SourceIn=op["sourceIn"]?.GetValue<double>()??0,
                    BlendIn=op["blendIn"]?.GetValue<double>()??0,Loop=op["loop"]?.GetValue<bool>()??true,InPlace=op["inPlace"]?.GetValue<bool>()??true};
                if(item.MotionClips.Count>0&&item.MotionClips.All(c=>c.IsPlaceholder))item.MotionClips.Clear();
                plan.Objects.Add(new AiObject {Id=id,Motions=new(){motion}});
                break;
            case "add_camera":
                plan.Cameras.Add(new AiCamera {Id=id,Name=label,Position=VectorArg("position"),Rotation=VectorArg("rotation"),
                    FocalLength=op["focalLength"]?.GetValue<float>()??35});
                break;
            case "camera_orbit":
            case "camera_path":
                if(camera==null)throw new ArgumentException("Unknown camera: "+id);
                var move=new AiCameraMovement();
                if(kind=="camera_path")
                {
                    move.Mode="Path";move.Path=McpPoints(op,"points");
                    move.Start=move.Path[0].Time;move.Duration=move.Path[^1].Time-move.Start;
                    move.TargetId=op["targetId"]?.GetValue<string>()??"";
                    move.AimAtTarget=move.TargetId!="";
                    // An aim path owns the camera rotation, as the Animated aim path switch does in the inspector.
                    if(op.ContainsKey("aimPoints")){move.AimPath=McpPoints(op,"aimPoints");move.AimAtTarget=true;}
                    move.PathTiming=move.AimPathTiming=op["timing"]?.GetValue<string>()??"Smooth authored";
                }
                else
                {
                    move.Mode="Orbit";move.TargetId=McpText(op,"targetId");move.Start=op["start"]?.GetValue<double>()??0;
                    move.Duration=McpNumber(op,"duration");move.Radius=(float)McpNumber(op,"radius");
                    move.OrbitDegrees=op["degrees"]?.GetValue<float>()??360;
                    move.StartHeight=move.EndHeight=op["height"]?.GetValue<float>()??2;
                }
                if(move.Start<0||move.Duration<=0||move.Start+move.Duration>doc.Duration+1e-7)
                    throw new ArgumentException("Camera travel must fit inside the shot.");
                plan.Cameras.Add(new AiCamera {Id=id,FocalLength=camera.FocalLength,Movement=move});
                break;
            case "camera_follow":
                if(camera==null)throw new ArgumentException("Unknown camera: "+id);
                var offset=VectorArg("offset");
                var aim=VectorArg("lookAtOffset");
                plan.Cameras.Add(new AiCamera { Id=id,FocalLength=camera.FocalLength,
                    Movement=new AiCameraMovement {Mode="None",Duration=doc.Duration},Follow=true,LookAt=true,TargetId=McpText(op,"targetId"),
                    FollowOffset=offset.Length==0?new[]{0f,2f,6f}:offset,LookAtOffset=aim.Length==0?new[]{0f,1f,0f}:aim,
                    Smoothness=op["smoothness"]?.GetValue<double>()??0 });
                break;
            default:throw new ArgumentException("Unknown edit operation: "+kind);
        }
        CompileAiPlan(plan,false,doc);
    }
    static List<AiPathPoint> McpPoints(JsonObject op,string key)
    {
        if(op[key] is not JsonArray {Count: >=2} points)
            throw new ArgumentException(key+" needs at least 2 points.");
        return points.Deserialize<List<AiPathPoint>>(AiDirectorClient.Json)??throw new ArgumentException("Invalid path points.");
    }
    string FindMcpModel(string relative)
    {
        if(string.IsNullOrEmpty(_projectPath))throw new ArgumentException("Save the project before importing a local GLB.");
        if(Path.IsPathRooted(relative)||relative.Contains(':')||!relative.EndsWith(".glb",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a project-relative .glb file.");
        string directory=Path.GetDirectoryName(Path.GetFullPath(_projectPath))!;
        string full=Path.GetFullPath(relative,directory);
        string sub=Path.GetRelativePath(directory,full);
        if(sub.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||Path.IsPathRooted(sub))
            throw new ArgumentException("The model must be inside the project directory.");
        string check=directory;
        foreach(string component in sub.Split(Path.DirectorySeparatorChar))
        {
            check=Path.Combine(check,component);
            if(File.GetAttributes(check).HasFlag(FileAttributes.ReparsePoint))
                throw new ArgumentException("Linked files and directories cannot be imported over MCP.");
        }
        using var stream=File.OpenRead(full);
        Span<byte> header=stackalloc byte[20];stream.ReadExactly(header);
        if(!header[..4].SequenceEqual("glTF"u8)||BinaryPrimitives.ReadUInt32LittleEndian(header[4..])!=2||
            BinaryPrimitives.ReadUInt32LittleEndian(header[8..])!=stream.Length||!header[16..20].SequenceEqual("JSON"u8))
            throw new ArgumentException("Use a self-contained glTF 2 binary (.glb) model whose header matches its file size.");
        uint length=BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
        // The JSON chunk is parsed from one in-memory array; Array.MaxLength is that array's real bound.
        if(length>Array.MaxLength||length>stream.Length-20)throw new ArgumentException("Invalid GLB metadata size.");
        var bytes=new byte[length];stream.ReadExactly(bytes);
        using var doc=JsonDocument.Parse(bytes);
        foreach(string field in new[]{"buffers","images"})
            if(doc.RootElement.TryGetProperty(field,out var records))
                foreach(var record in records.EnumerateArray())
                    if(record.TryGetProperty("uri",out var uri)&&uri.GetString()?.StartsWith("data:",StringComparison.OrdinalIgnoreCase)!=true)
                        throw new ArgumentException("The GLB must embed its external media.");
        return full;
    }
}
