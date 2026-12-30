using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunAgentConstructionChecksAndQuit()
    {
        try { await RunAgentConstructionChecks(); GetTree().Quit(0); }
        catch (Exception e) { GD.PushError("AGENT_CONSTRUCTION_FAILED " + e); GetTree().Quit(1); }
    }

    async Task RunAgentConstructionChecks()
    {
        string folder = ProjectSettings.GlobalizePath("res://output/agent-construction-checks/run-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(folder);
        int checks = 0;
        void Check(bool condition, string label) { Require(condition, "Agent construction: " + label); checks++; }
        string input = Path.Combine(folder, "Architecture.glb");
        var architecturalModel = new Node3D { Name = "Architecture" };
        try
        {
            using var patch = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            patch.Fill(new Color(.15f,.73f,.32f));
            var stone = new StandardMaterial3D { AlbedoTexture=ImageTexture.CreateFromImage(patch), Roughness=.69f };
            Attach(architecturalModel, new MeshInstance3D { Mesh=new BoxMesh { Size=new Vector3(1,3,.5f),Material=stone } },
                "EntranceColumn", new Transform3D(Basis.FromEuler(new Vector3(0,.65f,0)),new Vector3(2,1.5f,-4)), architecturalModel);
            Attach(architecturalModel, new MeshInstance3D { Mesh=new BoxMesh { Size=new Vector3(2,.1f,.6f) } },
                "Ledge", Transform3D.Identity, architecturalModel);
            WriteGlb(architecturalModel, input);
        }
        finally { architecturalModel.Free(); }

        NewSceneCore();
        var source=RestoreObject(new ObjectData { Id="architecture", Kind="imported", ModelPath=input, Name="Palace fragment",
            Position=new[]{10f,0,7},Rotation=new[]{0f,32,0},Scale=new[]{2f,1f,1.4f} },"");
        var column=AgentMeshes(source).Single(mesh=>mesh.Name.ToString().Contains("EntranceColumn",StringComparison.Ordinal));
        string path=source.Node.GetPathTo(column).ToString();
        var reference=column.GlobalTransform;
        var originalBounds=reference * column.GetAabb();
        var copied=AgentCopyGeometry("column-02","New column",source.Data.Id,path);
        Check(AgentCopyGeometry("column-03","Another",source.Data.Id,path).ModelPath==copied.ModelPath,
            "two placements of the same inspected mesh share a content-addressed model");
        bool rejected=false;
        try { AgentCopyGeometry("invalid","Invalid",source.Data.Id,"../missing"); }
        catch(ArgumentException) { rejected=true; }
        Check(rejected && !_entries.Any(e=>e.Data.Id=="invalid"), "invalid part does not add an object");
        var clone=RestoreObject(copied,"");
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        var cloneMesh=AgentMeshes(clone).Single();
        var cloneBounds=cloneMesh.GlobalTransform * cloneMesh.GetAabb();
        Check(originalBounds.Position.DistanceTo(cloneBounds.Position)<.001f && originalBounds.Size.DistanceTo(cloneBounds.Size)<.001f &&
            reference.Origin.DistanceTo(clone.Node.GlobalPosition)<.001f, "named column copy keeps its pivot and world geometry, including non-uniform parent scale");
        Check(clone.Data.Kind=="imported" && clone.Data.MotionClips.Count==0 && clone.Data.Path.Points.Count==0,
            "a frozen piece has its own editable transform timeline");
        var full=AgentCopyGeometry("facade-copy","Facade copy",source.Data.Id,"");
        var fullEntry=RestoreObject(full,"");
        Check(AgentMeshes(fullEntry).Count()==2, "whole-object copy retains both visible architectural pieces");
        var tetrahedron=new AiMeshGeometry {
            Vertices=new[] {new[]{0f,0,0},new[]{1f,0,0},new[]{0f,2,0},new[]{0f,0,3}},
            Triangles=new[]{0,2,1,0,1,3,0,3,2,1,2,3},
            Uvs=new[] {new[]{0f,0},new[]{1f,0},new[]{0f,1},new[]{1f,1}},
            MaterialObjectId=source.Data.Id,MaterialPart=path
        };
        var authored=AgentBuildMesh("capital","Faceted capital",tetrahedron);
        var solid=RestoreObject(authored,"");
        bool OutwardWinding(Mesh geometry)
        {
            var arrays=geometry.SurfaceGetArrays(0);
            var points=arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals=arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var indices=arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if(indices.Length==0)indices=Enumerable.Range(0,points.Length).ToArray();
            if(indices.Length!=12 || normals.Length!=points.Length)return false;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=points[indices[i]];var b=points[indices[i+1]];var c=points[indices[i+2]];
                var outward=(a+b+c)/3-new Vector3(.25f,.5f,.75f);
                if(normals[indices[i]].Dot(outward)<=0 || (b-a).Cross(c-a).Dot(outward)>=0)return false;
            }
            return true;
        }
        var surface=AgentMeshes(solid).Single().Mesh;
        Check(OutwardWinding(surface) && surface.GetAabb().Size.DistanceTo(new Vector3(1,2,3))<.001f,
            "nonplanar geometry has the authored dimensions, outward face normals and visible front winding");
        var texcoords=surface.SurfaceGetArrays(0)[(int)Mesh.ArrayType.TexUV].AsVector2Array();
        Check(texcoords.Distinct().Count()==4 && texcoords.Any(uv=>uv.IsEqualApprox(Vector2.One)),
            "authored UV coordinates survive mesh export and import");
        bool Reject(AiMeshGeometry invalid)
        {
            try { AgentBuildMesh("bad","Bad",invalid); return false; }
            catch(ArgumentException) { return true; }
        }
        Check(Reject(new(){Vertices=tetrahedron.Vertices,Triangles=new[]{0,1,4}}) &&
            Reject(new(){Vertices=tetrahedron.Vertices,Triangles=new[]{0,1,1}}) &&
            Reject(new(){Vertices=tetrahedron.Vertices,Triangles=new[]{0,1,2,3}}) &&
            Reject(new(){Vertices=tetrahedron.Vertices,Triangles=tetrahedron.Triangles,Uvs=new[]{new[]{0f,1}}}) &&
            Reject(new(){Vertices=new[]{new[]{float.NaN,0,0},new[]{1f,0,0},new[]{2f,1,0}},Triangles=new[]{0,1,2}}),
            "out-of-range indices, degenerate faces, incomplete triangles, invalid UV counts and nonfinite vertices are rejected");
        CheckSmoothing(Check);
        CheckWrittenParts(Check);
        await CheckShapesAndGroups(Check,folder);
        var onlyCopy=Snapshot();
        onlyCopy.Objects.RemoveAll(item=>item.Id!=copied.Id && item.Id!=authored.Id);
        Restore(onlyCopy,"");
        File.Move(input,input+".offline");
        string plain=Path.Combine(folder,"Independent.goprevis");
        SaveTo(plain); LoadProjectFromPath(plain);
        Check(_entries.Count==2 && _entries.All(e=>e.Data.ModelPath!.Contains("Independent.assets",StringComparison.Ordinal)),
            "plain save and reopen bundles the copy after the original scene object and model disappear");
        string archive=Path.Combine(folder,"Relocated.goprevispack");
        SaveSceneArchive(archive,false);
        LoadProjectFromPath(archive);
        var material=AgentMeshes(_entries.Single(e=>e.Data.Id==copied.Id)).Single().GetActiveMaterial(0) as BaseMaterial3D;
        using var image=material?.AlbedoTexture?.GetImage();
        Check(image!=null && image.GetPixel(0,0).G>.65f && Math.Abs(material!.Roughness-.69f)<.02f,
            "archive roundtrip preserves the selected part's embedded texture and PBR roughness");
        var movedMesh=AgentMeshes(_entries.Single(e=>e.Data.Id==authored.Id)).Single();
        var movedMaterial=movedMesh.GetActiveMaterial(0) as BaseMaterial3D;
        using var bakedTexture=movedMaterial?.AlbedoTexture?.GetImage();
        Check(OutwardWinding(movedMesh.Mesh) && bakedTexture!=null && bakedTexture.GetPixel(0,0).G>.65f,
            "archive roundtrip preserves an independently authored solid and its borrowed material and texture");
        GD.Print("AGENT_CONSTRUCTION_OK checks="+checks+" archive="+archive);
    }

    /// <summary>The outer face of a drum with a texture seam, a lid and a floor.</summary>
    static AiMeshGeometry Drum(int sides,double smooth)
    {
        var points=new System.Collections.Generic.List<float[]>();var triangles=new System.Collections.Generic.List<int>();
        for(int i=0;i<=sides;i++)
        {
            double a=i%sides*Math.Tau/sides;
            foreach(float y in new[]{0f,2f})points.Add(new[]{(float)Math.Sin(a),y,(float)Math.Cos(a)});
        }
        points.Add(new[]{0f,0,0});points.Add(new[]{0f,2,0});int floor=points.Count-2,lid=points.Count-1;
        for(int i=0;i<sides*2;i+=2)triangles.AddRange(new[]{i,i+2,i+3,i,i+3,i+1,lid,i+1,i+3,floor,i+2,i});
        return new(){Vertices=points.ToArray(),Triangles=triangles.ToArray(),SmoothAngle=smooth};
    }

    void CheckSmoothing(Action<bool,string> check)
    {
        // Normals as the finished GLB brings them back.
        (Vector3 Point,Vector3 Normal)[] Baked(AiMeshGeometry geometry)
        {
            var model=AssetRuntimeCache.ReadModel(AgentBuildMesh("drum","Drum",geometry).ModelPath!);
            try
            {
                var arrays=Descendants(model).OfType<MeshInstance3D>().Single().Mesh.SurfaceGetArrays(0);
                return arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Zip(arrays[(int)Mesh.ArrayType.Normal].AsVector3Array()).ToArray();
            }
            finally{model.Free();}
        }
        static bool Radial((Vector3 Point,Vector3 Normal) v)=>v.Normal.DistanceTo(new Vector3(v.Point.X,0,v.Point.Z))<.01f;
        static bool Level((Vector3 Point,Vector3 Normal) v)=>Math.Abs(v.Normal.Y)<.01f;
        var smooth=Baked(Drum(12,40));var rim=smooth.Where(v=>Math.Abs(v.Point.X)+Math.Abs(v.Point.Z)>.1f).ToArray();
        check(rim.Where(Level).Any()&&rim.Where(Level).All(Radial),"a column is round all the way, across its texture seam too");
        check(rim.Where(v=>!Level(v)).Any()&&rim.Where(v=>!Level(v)).All(v=>Math.Abs(v.Normal.Y)>.99f),"its lid meets the side in a sharp edge");
        check(Baked(Drum(12,0)).Where(Level).All(v=>!Radial(v)),"without an angle every face stays flat");
        check(Baked(Drum(12,20)).Where(Level).All(v=>!Radial(v)),"a smaller angle keeps the faces apart");
        var marked=Drum(12,40);marked.SharpEdges=new[]{new[]{6,7}};var edge=marked.Vertices[6];
        var beside=Baked(marked).Where(v=>Level(v)&&v.Point.DistanceTo(new Vector3(edge[0],edge[1],edge[2]))<.001f).ToArray();
        check(beside.Length==2&&beside.All(v=>!Radial(v)),"a marked edge stays sharp");
        var given=Drum(12,40);given.Normals=given.Vertices.Select(_=>new[]{0f,3f,0f}).ToArray();
        check(Baked(given).All(v=>v.Normal.DistanceTo(Vector3.Up)<.001f),"given normals are used as they are");
        var turned=Drum(12,40);(turned.Triangles[1],turned.Triangles[2])=(turned.Triangles[2],turned.Triangles[1]);
        check(Baked(turned).All(v=>v.Normal.IsFinite()&&v.Normal.LengthSquared()>.9f),"a face turned the wrong way does not spoil the normals");
    }

    async System.Threading.Tasks.Task CheckShapesAndGroups(Action<bool,string> check,string folder)
    {
        var before=Snapshot();
        System.Text.Json.Nodes.JsonObject Read(System.Text.Json.Nodes.JsonObject result)=>System.Text.Json.Nodes.JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!.AsObject();
        System.Text.Json.Nodes.JsonObject Edit(params object[] operations)=>Read(McpEdit(System.Text.Json.JsonSerializer.SerializeToNode(new{expectedRevision=McpDocumentRevision(),operations},AiDirectorClient.Json)!.AsObject(),default));
        System.Text.Json.Nodes.JsonNode Base(string id)=>Read(McpScene(new(){["query"]=id,["includeBase"]=true}))["objects"]!.AsArray().Single(o=>o!["id"]!.GetValue<string>()==id)!["base"]!;
        ObjectData Data(string id)=>_entries.Single(e=>e.Data.Id==id).Data;
        float Top(string id)=>PlacementWorldBounds(_entries.Single(e=>e.Data.Id==id)).End.Y;
        object Mark(string key)=>new{name="Set",key};
        Edit(new{op="create_group",id="set",name="Set",position=new[]{4f,0,0},rotation=new[]{0f,90,0},build=Mark("")},
            new{op="create_group",id="roof",parent="set",position=new[]{0f,3,0},build=Mark("roof")},
            new{op="create_shape",type="dome",id="dome",name="Dome",parent="roof",position=new[]{0f,0,1},shape=new{radius=1,height=1.2},color=new[]{.8f,.6f,.2f},build=Mark("dome")},
            new{op="add_camera",id="view",position=new[]{0f,2,8},rotation=new[]{0f,0,0},focalLength=35,build=Mark("view")});
        var dome=_entries.Single(e=>e.Data.Id=="dome");
        check(dome.Node.GlobalPosition.DistanceTo(new Vector3(5,3,0))<1e-4f&&Math.Abs(Top("dome")-4.2f)<1e-3f,"a part stands inside nested, turned groups");
        check(Data("set").Built?.Parts?.SequenceEqual(new[]{"roof","dome","view"})==true&&ChangedByHand(Data("dome")).Count==0,"the project knows what a script wrote");

        // By hand: the arrows of a value in Properties.
        Select(dome);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        check(_shapeBox!.Visible&&_shapeFields["height"].Value==1.2&&_builtBox!.Visible&&!_builtReset!.Visible,"Properties show the values of the dome and where it comes from");
        int history=_documentStore.UndoCount;string model=Data("dome").ModelPath!;var pose=dome.Node.GlobalTransform;
        var height=(PrecisionSpinBox)_shapeFields["height"];BeginNumericGesture();height.Value=1.4;height.Value=1.55;
        check(Math.Abs(Top("dome")-4.55f)<1e-3f&&Data("dome").ModelPath==model&&Data("dome").Shape!.Values["height"]==1.2,"while the mouse drags only the picture changes");
        EndNumericGesture();FinishShapeDrag();
        check(Data("dome").Shape!.Values["height"]==1.55&&Data("dome").ModelPath!=model&&Math.Abs(Top("dome")-4.55f)<1e-3f&&_documentStore.UndoCount==history+1,"letting go writes the value and the model as one step: "+Data("dome").Shape!.Values["height"]+" "+Top("dome")+" "+(_documentStore.UndoCount-history)+" "+_shapeDragging);
        check(_selected?.Data.Id=="dome"&&_entries.Single(e=>e.Data.Id=="dome").Node.GlobalTransform.IsEqualApprox(pose),"the dome stays selected and in place");
        check(_builtNote!.Text.Contains("height",StringComparison.Ordinal)&&_builtReset!.Visible&&Base("dome")["built"]!["changed"]!.AsArray().Single()!.GetValue<string>()=="height"&&Base("dome")["shape"]!["values"]!["height"]!.GetValue<double>()==1.55,"an agent reads the new value and that it was set by hand");
        _shapeFields["ribs"].Value=12;check(Data("dome").Shape!.Values["ribs"]==12&&_documentStore.UndoCount==history+2,"a typed value is one step as well");
        Undo();Undo();check(Data("dome").Shape!.Values["height"]==1.2&&Data("dome").Shape!.Values["ribs"]==0&&Math.Abs(Top("dome")-4.2f)<1e-3f,"Undo brings back the shape and its values");
        Redo();check(Data("dome").Shape!.Values["height"]==1.55&&Math.Abs(Top("dome")-4.55f)<1e-3f,"and Redo the change");
        Select(_entries.Single(e=>e.Data.Id=="dome"));TakeBuiltValues();check(Data("dome").Shape!.Values["height"]==1.2&&ChangedByHand(Data("dome")).Count==0,"one button takes the values of the script again");
        Undo();

        // Saved, opened, and turned into an ordinary model.
        string file=Path.Combine(folder,"Dome.goprevis");SaveTo(file);LoadProjectFromPath(file);
        check(Data("dome").Shape is {Version:1} saved&&saved.Values["height"]==1.55&&Data("dome").Built?.Shape?["height"]==1.2&&_cameras.Single(c=>c.Id=="view").Built?.Key=="view","values and marks are in the project");
        var picture=PlacementWorldBounds(_entries.Single(e=>e.Data.Id=="dome"));Select(_entries.Single(e=>e.Data.Id=="dome"));ConvertShapeToModel();
        check(Data("dome").Shape==null&&PlacementWorldBounds(_entries.Single(e=>e.Data.Id=="dome")).IsEqualApprox(picture)&&Data("dome").Parent?.TargetId=="roof"&&!_shapeBox.Visible,"as an ordinary model it looks the same and keeps its ID and group");
        check(ChangedByHand(Data("dome")).SequenceEqual(new[]{"shape"}),"a script leaves it alone from now on");Undo();check(Data("dome").Shape!=null,"Undo makes it editable again");
        string text=File.ReadAllText(file);string plain=Path.Combine(folder,"Older.goprevis");var node=System.Text.Json.Nodes.JsonNode.Parse(text)!;
        foreach(var item in node["Objects"]!.AsArray()){item!.AsObject().Remove("Shape");item.AsObject().Remove("Built");item.AsObject().Remove("OwnModel");}
        Directory.CreateDirectory(Path.ChangeExtension(plain,".assets"));foreach(var asset in Directory.GetFiles(Path.ChangeExtension(file,".assets"),"*",SearchOption.AllDirectories)){string to=Path.Combine(Path.ChangeExtension(plain,".assets"),Path.GetRelativePath(Path.ChangeExtension(file,".assets"),asset));Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(asset,to,true);}
        File.WriteAllText(plain,node.ToJsonString().Replace("Dome.assets","Older.assets",StringComparison.Ordinal));LoadProjectFromPath(plain);
        check(Data("dome").Shape==null&&Math.Abs(Top("dome")-4.55f)<1e-3f,"an older project without values shows the same dome");
        LoadProjectFromPath(file);

        // A newer kind of shape shows its saved model.
        Data("dome").Shape!.Version=99;Select(_entries.Single(e=>e.Data.Id=="dome"));check(_shapeBox.Visible&&!_shapeRows!.Visible&&_shapeNote!.Text.Contains("newer",StringComparison.Ordinal),"a dome of a newer program cannot be edited, only shown");Data("dome").Shape!.Version=1;

        // Groups by hand and through operations.
        Select(_entries.Single(e=>e.Data.Id=="roof"));DuplicateSelected();var second=_selected!;var inside=_entries.Single(e=>e.Data.Parent?.TargetId==second.Data.Id);
        check(second.Data.Name=="roof copy"&&inside.Data.ModelPath==Data("dome").ModelPath&&inside.Data.Built==null&&inside.Node.GlobalPosition.DistanceTo(_entries.Single(e=>e.Data.Id=="dome").Node.GlobalPosition)is >.74f and <.76f,"a duplicated group brings its contents, which belong to no script");
        Undo();var place=_entries.Single(e=>e.Data.Id=="dome").Node.GlobalTransform;
        Edit(new{op="set_item",id="dome",parent=""});check(Data("dome").Parent==null&&_entries.Single(e=>e.Data.Id=="dome").Node.GlobalTransform.IsEqualApprox(place),"taken out of its group a part stays where it is");
        Edit(new{op="set_item",id="dome",parent="roof"});check(Data("dome").Parent?.TargetId=="roof"&&_entries.Single(e=>e.Data.Id=="dome").Node.GlobalTransform.IsEqualApprox(place),"and back in");
        Edit(new{op="remove_item",id="roof"});check(Data("dome").Parent==null&&_entries.Single(e=>e.Data.Id=="dome").Node.GlobalTransform.IsEqualApprox(place),"a removed group leaves its parts where they stand");Undo();
        foreach(var (operation,word) in new (object,string)[]{(new{op="set_item",id="set",parent="roof"},"belong"),(new{op="set_item",id="dome",parent="nobody"},"nobody"),(new{op="set_item",id="roof",shape=new{height=2}},"type"),(new{op="set_item",id="dome",shape=new{height=-1}},"height")})
        {string message="";try{Edit(operation);}catch(ArgumentException error){message=error.Message;}check(message.Contains(word,StringComparison.Ordinal),"an operation that cannot work says why: "+message);}

        // The ground: a floor in its plane is reported, feet on it are not.
        Edit(new{op="extrude_profile",id="paving",profile=new{outline=new[]{new[]{-2f,-2f},new[]{2f,-2f},new[]{2f,2f},new[]{-2f,2f}},depth=.2f},position=new[]{0f,-.1f,0},rotation=new[]{-90f,0,0}},new{op="add_object",id="chair",assetId="box",position=new[]{6f,0,6}});
        var paving=PlacementWorldBounds(_entries.Single(e=>e.Data.Id=="paving"));ChangeSceneSetting(s=>{s.GroundHeight=paving.End.Y;s.GroundVisible=true;});
        Select(_entries.Single(e=>e.Data.Id=="chair"));_entries.Single(e=>e.Data.Id=="chair").Data.Position[1]+=paving.End.Y-PlacementWorldBounds(_entries.Single(e=>e.Data.Id=="chair")).Position.Y;SetTime(_time);
        async System.Threading.Tasks.Task<string[]> Ground(){var report=await CheckSetAsync(new(){Checks=new(){"ground"}},default);return report.Problems.Select(p=>p.Ids[0]).ToArray();}
        check((await Ground()).SequenceEqual(new[]{"paving"}),"the paving in the plane of the ground is reported, the foot of a chair is not");
        ChangeSceneSetting(s=>s.GroundVisible=false);check((await Ground()).Length==0,"nothing without the ground");ChangeSceneSetting(s=>s.GroundVisible=true);
        OpenSetCheckDialog();for(int i=0;i<200&&_setReport==null;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        float ground=_sceneSettings.GroundHeight;check(_setGround!.Visible&&_sceneSettings.GroundHeight==ground,"the window lists it and changes nothing by itself");
        LowerGroundUnderSet();check(_sceneSettings.GroundHeight<=paving.Position.Y+1e-4f&&(await Ground()).Length==0,"its button puts the ground under the floor");_setDialog!.Hide();
        Restore(before,"");
    }

    void CheckWrittenParts(Action<bool,string> check)
    {
        System.Text.Json.Nodes.JsonObject Call(string tool,object arguments)
        {
            var args=System.Text.Json.JsonSerializer.SerializeToNode(arguments,AiDirectorClient.Json)!.AsObject();
            var result=tool=="get_scene"?McpScene(args):McpEdit(args,default);
            return System.Text.Json.Nodes.JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())!.AsObject();
        }
        System.Text.Json.Nodes.JsonNode Edit(params object[] operations)=>Call("apply_edits",new{expectedRevision=McpDocumentRevision(),operations});
        System.Text.Json.Nodes.JsonNode Part(string id)=>Call("get_scene",new{query=id,includeBase=true})["objects"]!.AsArray().Single()!;
        object Shape(double height)
        {
            var drum=Drum(12,40);foreach(var point in drum.Vertices)point[1]*=(float)height/2;
            return new{vertices=drum.Vertices,triangles=drum.Triangles,smoothAngle=drum.SmoothAngle};
        }
        Edit(new{op="create_mesh",id="pillar-1",geometry=Shape(2),color=new[]{.2f,.4f,.6f}},new{op="create_mesh",id="pillar-2",geometry=Shape(2),position=new[]{3f,0,0}});
        check(Part("pillar-1")["base"]!["model"]!.GetValue<string>()==Part("pillar-2")["base"]!["model"]!.GetValue<string>(),"equal shapes share one model");
        Edit(new{op="key_property",id="pillar-1",path="Transform.Position.X",time=1,value=2});
        string before=Part("pillar-2").ToJsonString();
        Edit(new{op="replace_model",id="pillar-1",scope="this",geometry=Shape(3)});
        var data=_entries.Single(e=>e.Data.Id=="pillar-1").Data;
        check(Math.Abs(Part("pillar-1")["bounds"]!["max"]![1]!.GetValue<float>()-3)<.001f&&data.Appearance.ColorOverride![2]>.59f&&AnimationBindings("pillar-1").Single(b=>b.Path=="Transform.Position.X").Curve()!.Keys.Count>0&&data.ModelSource==null,
            "written geometry replaces a model and keeps the ID, color and keys");
        check(Part("pillar-2").ToJsonString()==before,"the other object with the same shape stays");
        Edit(new{op="set_item",id="pillar-1",name="Tall pillar",position=new[]{5f,0,0},color=new[]{1f,0,0}});
        check(Part("pillar-1")["name"]!.GetValue<string>()=="Tall pillar"&&Part("pillar-1")["base"]!["position"]![0]!.GetValue<float>()==5&&AnimationBindings("pillar-1").Single(b=>b.Path=="Transform.Position.X").Curve()!.Keys.Count==1,
            "stored values change without adding keys");
        string camera=ActiveCameraId;Edit(new{op="set_item",id=camera,position=new[]{1f,2,3},focalLength=50});
        var shown=Call("get_scene",new{includeBase=true})["cameras"]!.AsArray().Single(c=>c!["id"]!.GetValue<string>()==camera)!;
        check(shown["base"]!["focalLength"]!.GetValue<float>()==50&&shown["position"]![2]!.GetValue<float>()==3,"so do the values of a camera");
        string revision=McpDocumentRevision(),message="";
        try{Edit(new{op="set_item",id="pillar-1",position=new[]{9f,0,0}},new{op="create_mesh",id="flat",geometry=new{vertices=new[]{new[]{0,0,0},new[]{1,0,0},new[]{2,0,0}},triangles=new[]{0,1,2}}});}
        catch(ArgumentException error){message=error.Message;}
        check(message.Contains("create_mesh flat",StringComparison.Ordinal)&&McpDocumentRevision()==revision,"an error in a batch names its operation and changes nothing");
    }
}
