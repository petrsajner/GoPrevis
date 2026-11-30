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
}
