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
        bool structural=false,dryRun=args["dryRun"]?.GetValue<bool>()??false;
        var results=new JsonArray();
        double oldTime=_time;
        bool playing=_playing;
        string? selectedObject=_selected?.Data.Id,selectedCamera=_selectedCamera?.Id;
        bool touched=false,ahead=false;
        // What an operation measures in the scene counts from the operations before it.
        void ShowStaged()
        {
            if(!ahead)return;
            touched=true;ahead=false;StopHistoryPlayback();Restore(AiClone(staged),"",true);SetTime(oldTime);
        }
        try
        {
            foreach(var node in operations)
            {
                token.ThrowIfCancellationRequested();
                var op=node as JsonObject ?? throw new ArgumentException("Each operation must be an object.");
                string kind=McpText(op,"op"),id=McpId(op);
                GoPrevis.Mcp.EditorToolCatalog.ValidateEdit(op,kind);
                if(kind is "key_property" or "set_property" or "import_motion" or "reach" or "attach_object" or "release_object" or "move_hand_over" or "remove_hand_over")
                {
                    propertyOps.Add((kind,id,op));
                    continue;
                }
                if(propertyOps.Count!=0)throw new ArgumentException("Put operations that add or change items before those that write keys (set_property, key_property, import_motion, reach, attach_object, release_object and hand-overs).");
                Dictionary<string,FollowedPlace>? places=null;
                if(NeedsShownScene(staged,kind,id,op)){ShowStaged();places=FollowedNow();}
                // What belongs to a removed object or is held by it stays where it stands, as when it is deleted by hand.
                if(kind=="remove_item"&&staged.Objects.Any(o=>o.Parent?.TargetId==id||o.Attachments.Any(k=>k.TargetId==id)))
                {
                    ShowStaged();touched=ahead=true;DetachChildrenOf(id);staged=AiClone(Snapshot());
                }
                Entry? shown=null;
                if(StandsLike(staged,kind,id,op) is {} like){ShowStaged();shown=_entries.FirstOrDefault(e=>e.Data.Id==like);}
                try
                {
                    if(kind=="replace_model")results.Add(StageModelReplacement(staged,id,op));
                    else if(kind is "set_state" or "remove_state" or "set_working_state" or "set_state_change" or "remove_state_change")StageState(staged,kind,id,op,results);
                    else if(kind is "set_check" or "remove_check")StageCheck(staged,kind,id,op);
                    else if(kind is "add_shot" or "edit_shot" or "split_shot" or "remove_shot"){if(StageShot(staged,kind,id,op) is {} about)results.Add(about);}
                    else
                    {
                        if(kind=="remove_item")ForgetBuilt(staged,id,op);
                        if(kind is "follow_point" or "unfollow_point"){if(StageFollowOperation(staged,kind,id,op,places) is {} ended)results.Add(ended);}else StageMcpOperation(staged,kind,id,op,shown);
                        if(StageGrouping(staged,kind,id,op,shown) is {} note)results.Add(note);
                        if(kind=="remove_item"&&ShotsWithoutCamera(staged,id) is {} orphans)results.Add(orphans);
                    }
                }
                // In a batch of many operations the message alone does not say which one it is about.
                catch(ArgumentException error) when(operations.Count>1&&!error.Message.Contains(id,StringComparison.Ordinal)){throw new ArgumentException($"{error.Message} ({kind} {id})",error);}
                var lost=new List<(ObjectData,PointFollowData)>();SettleFollows(staged,lost,places);if(lost.Count>0)results.Add(DescribeLostFollows(kind,id,lost,places));
                structural=ahead=true;
            }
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
                if(kind is not ("key_property" or "set_property"))
                {
                    touched=true;
                    if(kind=="import_motion")foreach(var item in McpImportMotion(id,op).ToArray())results.Add(item!.DeepClone());
                    else results.Add(kind=="reach"?McpReach(id,op):McpHandOver(kind,id,op));
                    continue;
                }
                string path=McpText(op,"path");
                var b=AnimationBindings(id).FirstOrDefault(p=>p.Path==path)
                    ?? throw new ArgumentException("Unknown property on "+id+": "+path+". Use get_properties.");
                double value=McpNumber(op,"value");
                if(value<b.Minimum||value>b.Maximum||b.Discrete&&value!=Math.Round(value))
                    throw new ArgumentException("The value is outside the supported range for "+path+".");
                if(FollowOn(id,path)!=null)
                {
                    if(kind=="key_property")throw new ArgumentException(path+" of "+id+" follows a point, so it has no keys of its own. Use unfollow_point first.");
                    touched=true;MoveFollowed(id,path,value);results.Add(new JsonObject{["op"]=kind,["id"]=id,["path"]=path,["note"]="It follows a point; the offset changed so that the value is "+value.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture)+"."});continue;
                }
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
                else if(b.Apply!=null){b.Apply(value);if(id=="scene")ApplySceneSettings(_sceneSettings);}
                else throw new ArgumentException("This property does not support a base-value edit.");
                if(id=="scene"&&op["build"] is JsonObject written)MarkSceneBuilt(written,path,value);
                if(DecidingChange(id,path) is {} held)results.Add(new JsonObject{["op"]=kind,["id"]=id,["path"]=path,["note"]="Written into the shared scene. Now "+ChangeScopeName(held)+" shows "+SceneStates.Text(path,held.Values[path])+" instead; change that with set_state_change.",["overriddenBy"]=held.Id});
            }
            _propertyEditBefore=null;
            SetTime(oldTime);
            token.ThrowIfCancellationRequested();
            RefreshAnimatedProperties();
            RefreshSequenceInspector();
            RefreshTimelineSize();
            RefreshProjectDirtyState();
            if(dryRun)
            {
                Restore(before,"",true);RestoreInteractionSelection(selectedObject,selectedCamera);SetTime(oldTime);RefreshProjectDirtyState();SetPlaying(playing);
                return McpResult(new {dryRun=true,changes=operations.Count,revision=McpDocumentRevision(),selectedId=McpSelection,results=results.Count>0?results:null});
            }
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
            if(_playing!=playing)SetPlaying(playing);
            throw;
        }
        PushUndoSnapshot(before);
        _lastMcpUndoRevision=McpContentRevision();
        Status($"MCP applied {operations.Count} operations. Ctrl+Z restores the previous scene.");
        return McpResult(new {changes=operations.Count,revision=McpDocumentRevision(),selectedId=McpSelection,results=results.Count>0?results:null});
    }

    void StageMcpOperation(ProjectData doc,string kind,string id,JsonObject op,Entry? shown=null)
    {
        var item=doc.Objects.FirstOrDefault(e=>e.Id==id);
        var camera=doc.Cameras.FirstOrDefault(c=>c.Id==id);
        bool creating=kind is "add_object" or "import_glb" or "add_camera" or "copy_geometry" or "extrude_profile" or "create_mesh" or "create_image_plane" or "create_group" or "create_shape" or "copy_object";
        if(creating)
        {
            AiId(id);
            string? taken=id is "scene" or "selected"?"is a reserved word":item!=null?$"belongs to the object '{item.Name}'":camera!=null?$"belongs to the camera '{camera.Name}'":null;
            if(taken!=null)throw new ArgumentException($"Choose a new, unique ID for {kind}: {id} {taken}. Objects and cameras share one set of IDs.");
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
                plan.Fps=McpRate(op,"fps")??0;
                plan.Width=op["width"]?.GetValue<int>()??0;
                plan.Height=op["height"]?.GetValue<int>()??0;
                if(op.ContainsKey("duration") && plan.Duration<=0 || op.ContainsKey("fps") && plan.Fps<=0 ||
                    op.ContainsKey("width") && (plan.Width<=0 || plan.Height<=0))
                    throw new ArgumentException("Explicit shot dimensions, FPS and duration must be positive.");
                break;
            case "set_shots":
                if(id!="scene")throw new ArgumentException("Use id='scene' for the shot list.");
                var shots=new List<ShotData>();
                foreach(var node in op["shots"]!.AsArray())
                {
                    var row=(JsonObject)node!;string cameraId=McpText(row,"cameraId");
                    if(doc.Cameras.All(c=>c.Id!=cameraId))throw new ArgumentException("Unknown camera in the shot list: "+cameraId);
                    double start=McpNumber(row,"start"),end=McpNumber(row,"end");
                    if(end<=start)throw new ArgumentException("A shot must end after it starts.");
                    var shot=new ShotData{Name=row["name"]?.GetValue<string>()??ShotSequence.NextName(shots),CameraId=cameraId,Start=start,End=end,Notes=row["notes"]?.GetValue<string>()??""};
                    if(row["id"]?.GetValue<string>() is {Length:>0} known)shot.Id=known;
                    shot.StateId=row["stateId"]?.GetValue<string>()??doc.Shots.FirstOrDefault(s=>s.Id==shot.Id)?.StateId??"";if(shot.StateId=="scene")shot.StateId="";
                    if(shot.StateId!=""&&doc.States.All(s=>s.Id!=shot.StateId))throw new ArgumentException("Unknown state in the shot list: "+shot.StateId);
                    shots.Add(shot);
                }
                doc.Shots=shots;
                return;
            case "set_folder":case "remove_folder":StageFolder(doc,kind,id,op);return;
            case "set_sounds":
                if(id!="scene")throw new ArgumentException("Use id='scene' for the sounds.");
                var sounds=new List<SoundData>();
                foreach(var node in op["sounds"]!.AsArray())
                {
                    var row=(JsonObject)node!;string soundId=row["id"]?.GetValue<string>()??"";
                    var sound=doc.Sounds.FirstOrDefault(s=>s.Id==soundId)?.Copy()??new SoundData{Path=McpText(row,"path"),Name=""};
                    if(soundId!="")sound.Id=soundId;
                    if(row["path"]?.GetValue<string>() is {Length:>0} soundPath)
                    {
                        if(!Path.IsPathRooted(soundPath)||!AssetLocator.Exists(soundPath))throw new ArgumentException("Use the absolute path of an existing sound file: "+soundPath);
                        if(soundPath!=sound.Path)sound.Duration=0;sound.Path=Path.GetFullPath(soundPath);
                    }
                    sound.Name=row["name"]?.GetValue<string>()??(sound.Name!=""?sound.Name:Path.GetFileNameWithoutExtension(sound.Path));
                    sound.Start=McpNumber(row,"start");
                    if(row.ContainsKey("offset"))sound.Offset=McpNumber(row,"offset");
                    if(row.ContainsKey("duration"))sound.Duration=McpNumber(row,"duration");
                    if(row.ContainsKey("volumeDb"))sound.Volume=McpNumber(row,"volumeDb");
                    if(sound.Offset<0||sound.Duration<0)throw new ArgumentException("A sound's offset and duration must not be negative.");
                    sound.Muted=row["muted"]?.GetValue<bool>()??sound.Muted;sounds.Add(sound);
                }
                doc.Sounds=sounds;
                return;
            case "set_camera_optics":
                if(camera==null)throw new ArgumentException("Use the id of a camera for its optics.");
                var optics=camera.Optics;
                if(op.ContainsKey("sensorWidth"))optics.SensorWidth=(float)McpNumber(op,"sensorWidth");
                if(op.ContainsKey("shiftX"))optics.ShiftX=(float)McpNumber(op,"shiftX");
                if(op.ContainsKey("shiftY"))optics.ShiftY=(float)McpNumber(op,"shiftY");
                if(op.ContainsKey("aperture"))optics.Aperture=(float)McpNumber(op,"aperture");
                if(op.ContainsKey("focusDistance"))optics.FocusDistance=(float)McpNumber(op,"focusDistance");
                if(optics.SensorWidth<=0||optics.Aperture<=0||optics.FocusDistance<=0)throw new ArgumentException("Sensor width, aperture and focus distance must be positive.");
                optics.DepthOfField=op["depthOfField"]?.GetValue<bool>()??optics.DepthOfField;
                if(op["focusTargetId"]?.GetValue<string>() is {} focusTarget)
                {
                    if(focusTarget!=""&&doc.Objects.All(o=>o.Id!=focusTarget))throw new ArgumentException("Unknown focus target: "+focusTarget);
                    optics.FocusTargetId=focusTarget;
                }
                return;
            case "create_group":case "create_shape":case "copy_object":StageGroupOperation(doc,kind,id,op);return;
            case "set_item":
                // Stored values only. Keys, paths, tracking and states stay as they are.
                if(item==null&&camera==null)throw new ArgumentException("Unknown object or camera: "+id);
                float[] moveTo=VectorArg("position"),rotationTo=VectorArg("rotation"),scaleTo=VectorArg("scale"),colorTo=VectorArg("color");
                AiVector(moveTo,"Position");AiVector(rotationTo,"Rotation");AiVector(scaleTo,"Scale",scale:true);AiVector(colorTo,"Color");
                if(op.ContainsKey("folderId")){string? place=FolderFromArgs(doc,op);if(camera!=null)camera.FolderId=place;else item!.FolderId=place;}
                if(camera!=null)
                {
                    if(scaleTo.Length>0||colorTo.Length>0)throw new ArgumentException("A camera has no scale or color.");
                    if(op.ContainsKey("name"))camera.Name=label;
                    if(moveTo.Length==3)camera.Position=moveTo;if(rotationTo.Length==3)camera.Rotation=rotationTo;
                    if(op.ContainsKey("focalLength"))camera.FocalLength=(float)McpNumber(op,"focalLength") is >0 and var lens?lens:throw new ArgumentException("Camera lens must be a positive number of millimetres.");
                    if(op.ContainsKey("parent")||op.ContainsKey("shape")||op.ContainsKey("ownModel"))throw new ArgumentException("A camera has no parent, shape or model.");
                    return;
                }
                if(op.ContainsKey("focalLength"))throw new ArgumentException("Only a camera has a focal length.");
                if(op.ContainsKey("name"))item!.Name=label;
                var offsets=item!.Follows.Select(f=>f.Offset).ToArray();
                if(op.ContainsKey("parent"))StageParent(doc,item!,op["parent"]?.GetValue<string>()??"",true,shown);
                // A place given for the new parent is no "stay where you are", so what follows a point keeps its offset.
                if(moveTo.Length==3)for(int i=0;i<offsets.Length;i++)item.Follows[i].Offset=offsets[i];
                PlaceStored(item!,moveTo,rotationTo);if(scaleTo.Length==3)item!.Scale=scaleTo;
                if(op.ContainsKey("shape"))StageShape(item!,op);
                if(op.ContainsKey("ownModel"))item!.OwnModel=op["ownModel"]!.GetValue<bool>();
                if(colorTo.Length==3){item!.Appearance??=new();item.Appearance.ColorOverride=colorTo;}
                return;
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
            case "create_image_plane":
            {
                string imgFile = FindMcpImage(McpText(op, "image"));
                float w = (float)McpNumber(op, "width");
                float h = (float)McpNumber(op, "height");
                bool unshaded = op["unshaded"]?.GetValue<bool>() ?? false;
                bool doubleSided = op["doubleSided"]?.GetValue<bool>() ?? false;
                string alphaMode = op["alphaMode"]?.GetValue<string>() ?? "opaque";
                float[]? uvRect = op["uvRect"]?.Deserialize<float[]>();
                float roughness = (float)(op["roughness"]?.GetValue<double>() ?? 0.85);
                float metallic = (float)(op["metallic"]?.GetValue<double>() ?? 0.0);
                var planePos = VectorArg("position"); var planeRot = VectorArg("rotation"); var planeScale = VectorArg("scale");
                AiVector(planePos, "Position"); AiVector(planeRot, "Rotation"); AiVector(planeScale, "Scale", scale: true);
                var created = AgentBuildImagePlane(id, label, imgFile, w, h, unshaded, doubleSided, alphaMode, uvRect, roughness, metallic);
                created.Position = planePos.Length == 0 ? new float[3] : planePos;
                created.Rotation = planeRot.Length == 0 ? new float[3] : planeRot;
                created.Scale = planeScale.Length == 0 ? new[] { 1f, 1f, 1f } : planeScale;
                doc.Objects.Add(created);
                return;
            }
            case "set_part_visibility":
            {
                if (item == null) throw new ArgumentException("Unknown object for set_part_visibility: " + id);
                string partPath = McpText(op, "part");
                bool visible = op["visible"]?.GetValue<bool>() ?? throw new ArgumentException("set_part_visibility requires boolean 'visible'.");
                var liveEntry = _entries.FirstOrDefault(e => e.Data.Id == id);
                if (liveEntry != null && liveEntry.Data.ModelPath == item.ModelPath) partPath = liveEntry.Node.GetPathTo(AgentMeshPart(liveEntry, partPath)).ToString();
                item.Appearance ??= new ObjectAppearanceData();
                item.Appearance.PartOverrides ??= new List<PartOverrideData>();
                var existing = item.Appearance.PartOverrides.FirstOrDefault(o => SamePart(item, o.PartPath, partPath) && o.SurfaceIndex == null);
                if (existing == null)
                {
                    existing = new PartOverrideData { PartPath = partPath };
                    item.Appearance.PartOverrides.Add(existing);
                }
                existing.Hidden = !visible;
                return;
            }
            case "override_part_material":
            {
                if (item == null) throw new ArgumentException("Unknown object for override_part_material: " + id);
                string partPath = McpText(op, "part");
                int? surfIdx = op["surfaceIndex"] == null ? null : op["surfaceIndex"]!.GetValue<int>();
                if (surfIdx.HasValue && surfIdx.Value < 0) throw new ArgumentException("surfaceIndex must be non-negative.");
                var liveEntry = _entries.FirstOrDefault(e => e.Data.Id == id);
                if (liveEntry != null && liveEntry.Data.ModelPath == item.ModelPath)
                {
                    var meshInst = AgentMeshPart(liveEntry, partPath); partPath = liveEntry.Node.GetPathTo(meshInst).ToString();
                    if (surfIdx.HasValue && surfIdx.Value >= meshInst.Mesh.GetSurfaceCount())
                        throw new ArgumentException($"surfaceIndex {surfIdx.Value} is out of range for part '{partPath}' ({meshInst.Mesh.GetSurfaceCount()} surfaces).");
                }
                item.Appearance ??= new ObjectAppearanceData();
                item.Appearance.PartOverrides ??= new List<PartOverrideData>();
                bool clear = op["clear"]?.GetValue<bool>() ?? false;
                if (clear)
                {
                    item.Appearance.PartOverrides.RemoveAll(o => SamePart(item, o.PartPath, partPath) && o.SurfaceIndex == surfIdx);
                    return;
                }
                var ov = item.Appearance.PartOverrides.FirstOrDefault(o => SamePart(item, o.PartPath, partPath) && o.SurfaceIndex == surfIdx);
                if (ov == null)
                {
                    ov = new PartOverrideData { PartPath = partPath, SurfaceIndex = surfIdx };
                    item.Appearance.PartOverrides.Add(ov);
                }
                if (op["image"]?.GetValue<string>() is { Length: > 0 } relImg)
                {
                    string image = FindMcpImage(relImg);
                    using var decoded = Image.LoadFromFile(image);
                    if (decoded == null || decoded.IsEmpty()) throw new InvalidOperationException("Could not decode part override image: " + relImg);
                    ov.AlbedoTexturePath = image;
                }
                if (op["color"] != null)
                {
                    var col = op["color"]!.Deserialize<float[]>() ?? Array.Empty<float>();
                    if (col.Length is not (3 or 4) || col.Any(v => !float.IsFinite(v) || v < 0 || v > 1))
                        throw new ArgumentException("color must be 3 RGB or 4 RGBA values between 0 and 1.");
                    ov.AlbedoColor = col;
                }
                if (op["unshaded"] != null) ov.Unshaded = op["unshaded"]!.GetValue<bool>();
                if (op["doubleSided"] != null) ov.DoubleSided = op["doubleSided"]!.GetValue<bool>();
                if (op["alphaMode"]?.GetValue<string>() is { Length: > 0 } am)
                {
                    string norm = am.Trim().ToLowerInvariant();
                    if (norm is not ("opaque" or "alpha" or "scissor"))
                        throw new ArgumentException("alphaMode must be 'opaque', 'alpha', or 'scissor'.");
                    ov.AlphaMode = norm;
                }
                if (op["roughness"] != null)
                {
                    float r = (float)McpNumber(op, "roughness");
                    if (r < 0 || r > 1) throw new ArgumentException("roughness must be between 0 and 1.");
                    ov.Roughness = r;
                }
                if (op["metallic"] != null)
                {
                    float m = (float)McpNumber(op, "metallic");
                    if (m < 0 || m > 1) throw new ArgumentException("metallic must be between 0 and 1.");
                    ov.Metallic = m;
                }
                if (op["uvScale"] != null)
                {
                    var uvs = op["uvScale"]!.Deserialize<float[]>() ?? Array.Empty<float>();
                    if (uvs.Length != 2 || uvs.Any(v => !float.IsFinite(v) || Math.Abs(v) > 10000))
                        throw new ArgumentException("uvScale must be [su, sv] finite numbers.");
                    ov.UvScale = uvs;
                }
                if (op["uvOffset"] != null)
                {
                    var uvo = op["uvOffset"]!.Deserialize<float[]>() ?? Array.Empty<float>();
                    if (uvo.Length != 2 || uvo.Any(v => !float.IsFinite(v) || Math.Abs(v) > 10000))
                        throw new ArgumentException("uvOffset must be [ou, ov] finite numbers.");
                    ov.UvOffset = uvo;
                }
                return;
            }
            case "import_glb":
                string file=FindMcpModel(McpText(op,"file"));
                var pos=VectorArg("position");var rotation=VectorArg("rotation");var scale=VectorArg("scale");
                AiVector(pos,"Position");AiVector(rotation,"Rotation");AiVector(scale,"Scale",scale:true);
                doc.Objects.Add(new ObjectData {Id=id,Name=label,Kind="imported",ModelPath=StoreModel(file),ModelSource=ModelSourceOf(file),ModelAnimation="",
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
            throw new ArgumentException("Use a project-relative .glb file inside the project folder (for example '09c_Oberon.glb'), not an absolute path.");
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
    string FindMcpImage(string relative)
    {
        if (string.IsNullOrEmpty(_projectPath)) throw new ArgumentException("Save the project before using a project-relative image file.");
        string ext = Path.GetExtension(relative).ToLowerInvariant();
        if (Path.IsPathRooted(relative) || relative.Contains(':') || ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))
            throw new ArgumentException("Use a project-relative image file (.png, .jpg, .jpeg, .webp, .bmp) inside the project folder (for example 'oberon_clean.png').");
        string directory = Path.GetDirectoryName(Path.GetFullPath(_projectPath))!;
        string full = Path.GetFullPath(relative, directory);
        string sub = Path.GetRelativePath(directory, full);
        if (sub.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(sub))
            throw new ArgumentException("The image must be inside the project directory.");
        string check = directory;
        foreach (string component in sub.Split(Path.DirectorySeparatorChar))
        {
            check = Path.Combine(check, component);
            if (!File.Exists(check) && !Directory.Exists(check))
                throw new FileNotFoundException("Project image file not found: " + relative, full);
            if (File.GetAttributes(check).HasFlag(FileAttributes.ReparsePoint))
                throw new ArgumentException("Linked files and directories cannot be imported over MCP.");
        }
        return full;
    }
}
