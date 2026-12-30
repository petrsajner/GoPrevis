using Godot;
using GoPrevis.Mcp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    GoPrevisMcpHost? _mcpHost;
    GoPrevisMcpHttpServer? _mcpHttp;
    PopupMenu? _mcpMenu;
    const int McpToggle = 950, McpCopyConfig = 951, McpCopyUrl = 952;
    string? _lastMcpUndoRevision;
    bool _mcpPreviewBusy;
    bool _mcpManaged;
    double _nextMcpPreferenceCheck;
    string _mcpSessionRevision = Guid.NewGuid().ToString("N");

    string CurrentMcpHttpUrl => _mcpHttp?.EndpointUrl ?? $"http://127.0.0.1:{GoPrevisMcpHttpServer.DefaultPortStart}/mcp";

    void ConfigureMcpMenu(PopupMenu menu)
    {
        _mcpMenu = menu;
        menu.AddSeparator();
        menu.AddCheckItem("Allow local AI agents (MCP)", McpToggle);
        menu.SetItemTooltip(menu.GetItemIndex(McpToggle), "Applies to all GoPrevis windows and future launches on this account.");
        menu.AddItem("Copy MCP HTTP URL", McpCopyUrl);
        menu.AddItem("Copy MCP client configuration", McpCopyConfig);
        menu.IdPressed += id =>
        {
            if (id == McpToggle)
            {
                try
                {
                    LocalMcpAccess.SetEnabled(!LocalMcpAccess.Enabled);
                    UpdateMcpAccess(0, true);
                }
                catch (Exception e) { Error("Could not update local AI access: " + e.Message); }
            }
            if (id == McpCopyUrl)
            {
                string url = CurrentMcpHttpUrl;
                DisplayServer.ClipboardSet(url);
                Status($"MCP HTTP endpoint copied: {url}");
            }
            if (id == McpCopyConfig)
            {
                string url = CurrentMcpHttpUrl;
                var config = new { mcpServers = new { goprevis = new { type = "http", url } } };
                DisplayServer.ClipboardSet(JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
                Status($"Streamable HTTP MCP configuration copied ({url}). Start GoPrevis before connecting an AI client.");
            }
        };
    }

    void RefreshMcpMenuState(bool enabled)
    {
        if (_mcpMenu == null) return;
        int toggleIndex = _mcpMenu.GetItemIndex(McpToggle);
        if (toggleIndex < 0) return;
        _mcpMenu.SetItemChecked(toggleIndex, enabled);
        string tooltip = enabled && _mcpHttp != null
            ? $"Streamable HTTP MCP listening at {_mcpHttp.EndpointUrl}. Applies to all GoPrevis windows and future launches on this account."
            : "Applies to all GoPrevis windows and future launches on this account.";
        _mcpMenu.SetItemTooltip(toggleIndex, tooltip);
    }

    void CloseMcpWithEditor()
    {
        _mcpHttp?.Dispose();
        _mcpHttp = null;
        _mcpHost?.CloseWithEditor();
        _mcpHost = null;
    }

    void InitializeMcpAccess()
    {
        _mcpManaged = !DiagnosticRun || OS.GetCmdlineUserArgs().Contains("--enable-mcp");
        UpdateMcpAccess(0, true);
    }

    void UpdateMcpAccess(double elapsed, bool force = false)
    {
        if (!_mcpManaged) return;
        _nextMcpPreferenceCheck -= elapsed;
        if (!force && _nextMcpPreferenceCheck > 0) return;
        _nextMcpPreferenceCheck = 1;
        bool enabled = false;
        try
        {
            enabled = LocalMcpAccess.Enabled;
            string? failure = _mcpHost?.LastError ?? _mcpHttp?.LastError;
            if (enabled && failure != null)
            {
                _mcpHttp?.Dispose();
                _mcpHttp = null;
                _mcpHost?.Dispose();
                _mcpHost = null;
                _nextMcpPreferenceCheck = 5;
                RefreshMcpMenuState(false);
                Status("Local MCP connection interrupted. Retrying in five seconds. " + failure);
                return;
            }
            if (enabled != (_mcpHost != null && _mcpHttp != null)) SetMcpEnabled(enabled);
        }
        catch (Exception e)
        {
            _mcpHttp?.Dispose();
            _mcpHttp = null;
            _mcpHost?.Dispose();
            _mcpHost = null;
            _nextMcpPreferenceCheck = 15;
            Status("Local MCP unavailable: " + e.Message);
        }
        RefreshMcpMenuState(enabled);
    }

    void SetMcpEnabled(bool enabled)
    {
        if (enabled)
        {
            _mcpHttp?.Dispose();
            _mcpHttp = null;
            _mcpHost?.Dispose();
            _mcpHost = null;
            var host = new GoPrevisMcpHost(HandleMcpRequest);
            GoPrevisMcpHttpServer? http = null;
            try
            {
                host.Start();
                string appDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? AppContext.BaseDirectory;
                http = new GoPrevisMcpHttpServer(host, AppVersion, appDir);
                http.Start();
            }
            catch
            {
                http?.Dispose();
                host.Dispose();
                throw;
            }
            _mcpHost = host;
            _mcpHttp = http;
            _mcpSessionRevision = Guid.NewGuid().ToString("N");
            if (GetWindow().HasFocus()) host.MarkActive();
        }
        else
        {
            _mcpHttp?.Dispose();
            _mcpHttp = null;
            _mcpHost?.Dispose();
            _mcpHost = null;
            Status("Local AI access disabled for this account.");
        }
    }
    string? McpSelection => _selected?.Data.Id ?? _selectedCamera?.Id;
    string McpContentRevision() => ProjectDocumentStore.ComputeSha256Hex(
        $"{_mcpSessionRevision}\n{_documentStore.Revision}\n{_projectPath}\n{ProjectContentHash()}");
    string McpDocumentRevision() => ProjectDocumentStore.ComputeSha256Hex(
        FormattableString.Invariant($"{McpContentRevision()}\n{McpSelection}\n{_time:R}"));
    string McpId(JsonObject args)
    {
        string id = McpText(args,"id");
        return id == "selected" ? McpSelection ?? throw new ArgumentException("Select an object or camera first.") : id;
    }
    static string McpText(JsonObject args,string key) =>
        args[key]?.GetValue<string>() is { Length: >0 } text ? text : throw new ArgumentException(key+" is required.");
    /// <summary>A frame rate, or null when it is not given. 23.976 means 24000/1001.</summary>
    static double? McpRate(JsonNode args,string key)
    {
        if(args[key] is not {} node)return null;
        if(node.GetValueKind()!=JsonValueKind.Number||!double.TryParse(node.ToJsonString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double fps)||fps<=0)throw new ArgumentException(key+" must be a positive number.");
        return FrameRates.Exact(fps);
    }
    static double McpNumber(JsonObject args,string key) =>
        args[key]?.GetValue<double>() is double n && double.IsFinite(n) ? n : throw new ArgumentException(key+" must be a finite number.");
    static JsonObject McpResult(object value) => new() { ["content"]= new JsonArray(new JsonObject {
        ["type"]="text", ["text"]=JsonSerializer.Serialize(value,AiDirectorClient.Json) }) };
    static JsonObject McpError(string text) => new() { ["isError"]=true, ["content"]=new JsonArray(new JsonObject {
        ["type"]="text", ["text"]=text }) };

    /// <summary>What a person or a running job does that a command would break, in words for the agent; null when nothing is in the way.</summary>
    string? McpObstacle(bool reading, bool rendering, bool attended)
    {
        if (_exportBusy || _animatedExportJob?.State == "running") return "it is exporting.";
        if (_aiBusy) return "the AI Director is working.";
        if (_mcpPreviewBusy) return "it is rendering a preview or a check.";
        if (_projectTransitionActive) return "it asks what to do with unsaved changes.";
        if (reading) return null;
        if (_numericGesture) return "a value is being dragged.";
        if (_rightDown || _middleDown || Input.IsMouseButtonPressed(MouseButton.Left)) return "a mouse button is held down.";
        if (rendering) return null;
        // A tooltip is a window as well, but it cannot take the focus. It stays for as long as the mouse rests on something.
        if (Descendants(this).OfType<Window>().FirstOrDefault(w => w.Visible && !w.GetFlag(Window.Flags.NoFocus)) is { } window)
            return window is PopupMenu ? "a menu is open." : $"the window \"{window.Title}\" is open.";
        // A field keeps the focus after Enter; only a field with a cursor in it is being edited.
        if (GetViewport().GuiGetFocusOwner() is Control field and (LineEdit { Editable: true } or TextEdit { Editable: true }) && (field is not LineEdit line || line.IsEditing()))
        {
            if (attended) return "somebody is typing in a text field.";
            field.ReleaseFocus(); // The person went to another program; the field takes its text like after a click elsewhere.
        }
        return null;
    }

    async Task<JsonNode> HandleMcpRequest(string method,JsonElement parameters,CancellationToken cancellation)
    {
        JsonNode result;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (method == "tools/list") result = EditorToolCatalog.List();
            else if (method == "tools/call")
            {
                string name=parameters.GetProperty("name").GetString() ?? "";
                var args=parameters.TryGetProperty("arguments",out var input)
                    ? JsonNode.Parse(input.GetRawText()) as JsonObject ?? throw new ArgumentException("Expected an arguments object.")
                    : new JsonObject();
                if(name is "get_scene_export_status" or "cancel_scene_export")
                    return McpAnimatedExportStatus(args,name=="cancel_scene_export");
                if(name is "get_render_batch_status" or "cancel_render_batch")
                    return McpBatchRenderStatus(args,name=="cancel_render_batch");
                bool reading=name is "get_scene" or "get_states" or "get_properties" or "search_library" or "inspect_object";
                bool rendering=name is "inspect_view" or "preview_frame" or "sample_scene" or "query_visibility" or "render_batch" or "check_continuity" or "check_scene" or "find_outdated_renders" or "preview_cut";
                if (McpObstacle(reading, rendering, GetWindow().HasFocus()) is { } obstacle)
                    throw new InvalidOperationException("The editor is busy: " + obstacle + " Finish that and retry.");
                result = name switch
                {
                    "export_animated_scene" => McpStartAnimatedExport(args),
                    "export_cut" => McpStartCutExport(args),
                    "preview_cut" => await McpPreviewCut(args,cancellation),
                    "set_workspace" => McpWorkspace(args),
                    "render_batch" => McpStartBatchRender(args),
                    "sample_scene" => McpSampleScene(args),
                    "query_visibility" => await McpQueryVisibility(args,cancellation),
                    "export_selection_project" => McpExportSelectionProject(args),
                    "open_project" => McpOpenProject(args),
                    "save_project" => McpSaveProject(args, false),
                    "save_project_as" => McpSaveProject(args, true),
                    "get_scene" => McpScene(args),
                    "get_properties" => McpProperties(args),
                    "get_states" => McpStates(args),
                    "check_scene" => await McpCheckScene(args,cancellation),
                    "check_continuity" => await McpCheckContinuity(args,cancellation),
                    "find_outdated_renders" => await McpFindOutdated(args,cancellation),
                    "inspect_object" => McpResult(AgentInspectObject(args)),
                    "inspect_view" => await McpInspectionView(args,cancellation),
                    "search_library" => McpJsonText(AiReadTool("search_library",args).GetAwaiter().GetResult()),
                    "apply_edits" => McpEdit(args,cancellation),
                    "preview_frame" => await McpPreview(args,cancellation),
                    "select_item" => McpSelect(args),
                    "set_playhead" => McpPlayhead(args),
                    "undo_edit" => McpUndo(args),
                    _ => throw new ArgumentException("Unknown GoPrevis tool: "+name)
                };
            }
            else throw new ArgumentException("Unsupported MCP method.");
        }
        catch(Exception ex) { result=McpError(ex.Message); }
        return result;
    }
    static JsonObject McpJsonText(string json) => new() { ["content"]=new JsonArray(new JsonObject { ["type"]="text", ["text"]=json }) };
    static (string Query,int Offset,int Limit) McpPage(JsonObject args)
    {
        string query=args["query"]?.GetValue<string>()??"";
        int offset=args["offset"]?.GetValue<int>()??0,limit=args["limit"]?.GetValue<int>()??50;
        if(offset<0||limit<0)throw new ArgumentException("offset and limit cannot be negative.");
        return(query,offset,limit);
    }
    JsonObject McpScene(JsonObject args)
    {
        var (query,offset,limit)=McpPage(args);
        var stored=args["includeBase"]?.GetValue<bool>()==true?Snapshot():null;
        var storedObjects=stored?.Objects.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var matched=_entries.Where(e=>e.Data.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||e.Data.Id==query).ToArray();
        var objects=matched.Skip(offset).Take(limit).Select(e=>
        {
            var b=PlacementWorldBounds(e);
            return new {id=e.Data.Id,name=e.Data.Name,kind=e.Data.Kind,assetId=e.Data.LibraryModelId,folderId=FolderOf(e)?.Id,
                position=Array3(e.Node.GlobalPosition),rotation=Array3(e.Node.GlobalRotationDegrees),scale=Array3(e.Node.Scale),
                parent=ParentIdAt(e.Data,_time) is {Length:>0} holder?holder:null, attachments=e.Data.Attachments.Count>0?DescribeAttachments(e):null, follows=DescribeFollows(e), swappedSides=e.Node is RiggedActor{TrueSides:false}?true:(bool?)null, visible=e.Shown, hiddenBy=VisibilityReason(e).HiddenBy, model=e.Data.ModelSource==null?null:ModelLabel(e.Data.ModelPath,e.Data.ModelSource), bounds=new {min=Array3(b.Position),max=Array3(b.End)},
                pathPoints=e.Data.Path.Points.Count,faceTravel=e.Data.Path.OrientToPath,motionClips=e.Data.MotionClips.Count,
                @base=storedObjects?.GetValueOrDefault(e.Data.Id) is {} d?new{position=StoredPosition(d),rotation=StoredRotation(d),scale=d.Scale,parent=d.Parent?.TargetId,shape=d.Shape==null?null:new{type=d.Shape.Type,version=d.Shape.Version,values=d.Shape.Values,points=ParametricShapes.Points(d.Shape).Select(p=>p.Key)},positionKeys=stored==null||KeyedPositionAxes(stored,d) is not {Count:>0} keyed?null:keyed,ownModel=d.OwnModel?true:(bool?)null,built=DescribeBuilt(d.Built,d.Id,()=>ChangedByHand(d)),color=d.Appearance?.ColorOverride,model=d.Kind=="imported"&&AssetLocator.Exists(d.ModelPath)?AssetRuntimeCache.ContentKey(d.ModelPath!):null}:null};
        });
        string revision=McpDocumentRevision();
        return McpResult(new {project=ProjectDisplayName,projectPath=_projectPath,editorPid=System.Environment.ProcessId,version=AppVersion,mcpUrl=_mcpHttp?.EndpointUrl,revision,unsaved=_projectDirty,selectedId=McpSelection,
            activeCameraId=ActiveCameraId,time=_time,duration=_duration,fps=_fps,width=ProjectResolution.X,height=ProjectResolution.Y,totalObjects=matched.Length,offset,workingStateId=_states.Count==0?null:_workingStateId==""?"scene":_workingStateId,states=_states.Count==0?null:_states.Select(s=>new{id=s.Id,name=s.Name}),
            workspace=_workspacePreset,cameraPicture=CameraPicture,pictureSource=FilmPicture?"Film":"Camera",currentShotId=CurrentShot?.Id,filmDuration=ShotSequence.Length(PlacedShots()),
            shots=PlacedShots().Select((s,i)=>new{place=i+1,id=s.Shot.Id,name=s.Shot.Name,cameraId=s.Shot.CameraId,start=s.Shot.Start,end=s.Shot.End,stateId=s.Shot.StateId==""?null:s.Shot.StateId,cutStart=s.CutStart,notes=s.Shot.Notes}),sounds=_sounds.Select(s=>new{id=s.Id,name=s.Name,path=s.Path,start=s.Start,offset=s.Offset,duration=s.Duration,volumeDb=s.Volume,muted=s.Muted,problem=FileOf(s).Problem}),
            coordinates="Y up; metres; Euler degrees; camera looks down local -Z",folders=_folders.Count==0?null:_folders.Select(f=>new{id=f.Id,name=f.Name,parentId=f.ParentId==""?null:f.ParentId,section=f.Section,hidden=f.Hidden,locked=f.Locked}),objects,
            cameras=_cameras.Select(c=>new{id=c.Id,name=c.Name,folderId=FolderById(c.FolderId)?.Id,position=Array3(c.Rig.GlobalPosition),rotation=Array3(c.Rig.GlobalRotationDegrees),forward=Array3(-c.Rig.ShotCamera.GlobalBasis.Z.Normalized()),lens=c.Rig.FocalLengthMm,optics=c.Optics,@base=stored?.Cameras.FirstOrDefault(k=>k.Id==c.Id) is {} d?new{position=d.Position,rotation=d.Rotation,focalLength=d.FocalLength,built=DescribeBuilt(d.Built,d.Id,()=>ChangedByHand(d))}:null})});
    }
    JsonObject McpProperties(JsonObject args)
    {
        string id=McpId(args);
        var (query,offset,limit)=McpPage(args);
        var bindings=AnimationBindings(id);
        if(bindings.Count==0)throw new ArgumentException("Unknown target: "+id);
        var filtered=bindings.Where(b=>(b.Path+" "+b.Label).Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        return McpResult(new { id,total=filtered.Length,revision=McpDocumentRevision(),properties=filtered.Skip(offset).Take(limit)
            .Select(b=>new {path=b.Path,b.Label,b.Unit,b.Minimum,b.Maximum,b.Discrete,value=ShownValue(b),keys=b.Curve()?.Keys.Count??0,shared=DecidingChange(id,b.Path)==null?(double?)null:b.Read(),overriddenBy=DecidingChange(id,b.Path) is {} held?new{changeId=held.Id,scope=ChangeScopeName(held)}:null}) });
    }
    JsonObject McpSelect(JsonObject args)
    {
        string id=McpId(args);
        if(_entries.FirstOrDefault(e=>e.Data.Id==id) is {} entry) Select(entry);
        else if(_cameras.FirstOrDefault(c=>c.Id==id) is {} camera)
        {if(ActiveCameraId!=id)PushUndo();SelectCamera(camera);}
        else throw new ArgumentException("Unknown target: "+id);
        return McpResult(new {selectedId=McpSelection,revision=McpDocumentRevision()});
    }
    JsonObject McpPlayhead(JsonObject args)
    {
        double time=McpNumber(args,"time");AiTime(time,_duration,"Playhead");
        StopHistoryPlayback();SetTime(time);if(CutMode)FollowCut();
        return McpResult(new {time=_time,revision=McpDocumentRevision()});
    }
    JsonObject McpUndo(JsonObject args)
    {
        string revision=McpText(args,"expectedRevision");
        if(revision!=McpDocumentRevision()||McpContentRevision()!=_lastMcpUndoRevision||!_documentStore.CanUndo)
            throw new InvalidOperationException("The latest edit is no longer this MCP batch. Read the scene again.");
        Undo();_lastMcpUndoRevision=null;
        return McpResult(new {undone=true,revision=McpDocumentRevision()});
    }
    async Task<JsonObject> McpInspectionView(JsonObject args,CancellationToken cancellation)
    {
        _mcpPreviewBusy=true;
        try
        {
            var image=await AgentInspectView(args,cancellation);
            const string pngPrefix="data:image/png;base64,";
            if(!image.DataUrl.StartsWith(pngPrefix,StringComparison.Ordinal))
                throw new InvalidOperationException("The inspection camera did not produce a PNG.");
            return new JsonObject {["content"]=new JsonArray(
                new JsonObject {["type"]="image",["mimeType"]="image/png",["data"]=image.DataUrl[pngPrefix.Length..]},
                new JsonObject {["type"]="text",["text"]=image.Caption})};
        }
        finally { _mcpPreviewBusy=false; }
    }

    async Task<JsonObject> McpPreview(JsonObject args,CancellationToken cancellation)
    {
        var shot=McpShot(args);
        string cameraId=args["cameraId"]?.GetValue<string>()??(shot is {} filmed?ShotCamera(filmed.Shot.Shot).Id:ActiveCameraId);
        var source=_cameras.SingleOrDefault(c=>c.Id==cameraId)??throw new ArgumentException("Unknown camera.");
        double time=shot?.Time??args["time"]?.GetValue<double>()??_time;AiTime(time,_duration,"Preview time");
        if(time!=_time && _propertyEditBefore!=null)
            throw new InvalidOperationException("Finish the current property edit before previewing another time.");
        int width=args["width"]?.GetValue<int>()??640;
        if(width<160||width>1280)throw new ArgumentException("Width must be between 160 and 1280.");
        int height=Math.Max(1,(int)Math.Round(width/ProjectAspect));
        if(height>1280){width=Math.Max(1,(int)Math.Round(width*1280.0/height));height=1280;}
        double previous=_time;
        bool playing=_playing;
        var view=new SubViewport {Size=new Vector2I(width,height),World3D=_sceneViewport.World3D,
            RenderTargetUpdateMode=SubViewport.UpdateMode.Once,PositionalShadowAtlasSize=2048,Msaa3D=Viewport.Msaa.Msaa2X};
        try
        {
            _mcpPreviewBusy=true;
            StopHistoryPlayback();
            if(ViewFor(McpStateId(args)??shot?.Shot.Shot.StateId,cameraId,McpHidden(args)) is {} shown){_sceneView=shown;SetTime(time);}
            else if(time!=previous)SetTime(time);
            AddChild(view);
            var camera=new Camera3D {Current=true,CullMask=1};source.Rig.CopyLensTo(camera);
            view.AddChild(camera);camera.GlobalTransform=source.Rig.ShotCamera.GlobalTransform;
            using var focus=CaptureFocus(view,camera,source.Rig);
            using var image=await CaptureShotImage(view,cancellation);
            var content=new JsonArray(new JsonObject {["type"]="image",["mimeType"]="image/png",["data"]=Convert.ToBase64String(image.SavePngToBuffer())});
            if(shot is {} seen)content.Add(new JsonObject {["type"]="text",["text"]=DescribeShotFrame(seen.Shot,time)});
            return new JsonObject {["content"]=content};
        }
        finally
        {
            view.QueueFree();
            bool other=_sceneView!=null;_sceneView=null;
            if(other||time!=previous)SetTime(previous);
            _mcpPreviewBusy=false;
            if(playing)SetPlaying(true);
        }
    }
}
