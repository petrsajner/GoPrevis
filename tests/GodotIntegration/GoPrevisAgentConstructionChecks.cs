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
