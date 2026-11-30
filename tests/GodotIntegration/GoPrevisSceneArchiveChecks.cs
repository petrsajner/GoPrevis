using Godot;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunSceneArchiveChecksAndQuit()
    {
        try { await RunSceneArchiveChecks();GetTree().Quit(0); }
        catch(Exception e) { GD.PushError("SCENE_ARCHIVE_FAILED "+e);GetTree().Quit(1); }
    }

    async Task RunSceneArchiveChecks()
    {
        string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/scene-archive-checks/run-"+Guid.NewGuid().ToString("N")[..10]));
        string source=Path.Combine(folder,"source"),moved=Path.Combine(folder,"moved");
        Directory.CreateDirectory(source);Directory.CreateDirectory(moved);
        int checks=0;
        void Check(bool ok,string message) { Require(ok,"Scene archive: "+message);checks++; }
        static string Hash(string file) { using var f=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(f)); }
        using(var pixels=Image.CreateEmpty(4,4,false,Image.Format.Rgba8))
        {
            pixels.Fill(new Color(.15f,.8f,.25f));
            pixels.SavePng(Path.Combine(source,"leaf green.png"));
        }
        // Real glTF with relative external binary geometry and URL-escaped image filename.
        using(var file=new BinaryWriter(File.Create(Path.Combine(source,"triangle.bin"))))
        {
            foreach(float v in new float[]{0,0,0,1,0,0,0,1,0,0,0,1,0,0,1})file.Write(v);
        }
        const string triangle="""
            {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"Textured triangle","mesh":0}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_0":1},"material":0}]}],
             "materials":[{"doubleSided":true,"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}],
             "textures":[{"source":0}],"images":[{"uri":"leaf%20green.png"}],"buffers":[{"uri":"triangle.bin","byteLength":60}],
             "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":24}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},
             {"bufferView":1,"componentType":5126,"count":3,"type":"VEC2"}]}
            """;
        string model=Path.Combine(source,"triangle.gltf");File.WriteAllText(model,triangle);
        string img=Path.Combine(source,"leaf green.png");
        string bvh=Path.Combine(source,"actor.bvh");
        File.Copy(MotionCatalog.MaterializeSource(MotionCatalog.Find("human-walk-gesture")!),bvh);
        NewSceneCore();
        var obj=RestoreObject(new ObjectData{Kind="imported",ModelPath=model,Name="Portable prop"},"");
        var second=RestoreObject(new ObjectData{Kind="imported",ModelPath=model,Name="Second instance",Position=new[]{2f,0f,0f}},"");
        var human=AddObject("actor",Vector3.Zero,"Walker");AppendMotion(human,bvh,.01f);
        var fox=AddFox(Vector3.Right*3,true);SetTime(.25);
        var x=obj.Data.PropertyAnimation.Channels["Transform.Position.X"]=new();PropertyCurveRuntime.Upsert(x,0,0);PropertyCurveRuntime.Upsert(x,2,3);
        _cameras[0].Reference=new CameraReferenceData{Path=img,Enabled=false};
        SetTime(.5);string archive=Path.Combine(folder,"shot.goprevispack");
        int history=_undo.Count;string priorPath=_projectPath;
        SaveSceneArchive(archive,false);
        Check(File.Exists(archive)&&_undo.Count==history&&_projectPath==priorPath,"export leaves the live document and its history intact");
        using(var zip=ZipFile.OpenRead(archive))
        {
            var names=zip.Entries.Select(e=>e.FullName).ToArray();
            Check(names.Contains("manifest.json")&&names.Contains("project.goprevis")&&names.Contains("scene.glb"),"a standard ZIP exposes a manifest, editable scene and portable interchange GLB");
            using var input=new StreamReader(zip.GetEntry("project.goprevis")!.Open());string text=input.ReadToEnd();
            var json=JsonSerializer.Deserialize<ProjectData>(text)!;
            Check(json.Objects[0].ModelPath==json.Objects[1].ModelPath&&json.Objects[0].ModelPath!.StartsWith("assets/")&&!text.Contains(source,StringComparison.OrdinalIgnoreCase),"repeated models share a packaged asset and paths are relative");
            Check(json.Objects.Single(o=>o.Id==fox.Data.Id).MotionClips.All(c=>c.MotionPath==json.Objects.Single(o=>o.Id==fox.Data.Id).ModelPath),"native clip actions refer to the packaged model");
            string preview=Path.Combine(folder,"interchange.glb");zip.GetEntry("scene.glb")!.ExtractToFile(preview);
            using var g=new GltfDocument();using var st=new GltfState();
            Check(g.AppendFromFile(preview,st)==Godot.Error.Ok&&st.GetMeshes().Count>0&&st.GetCameras().Count>0,"the interchange GLB opens independently with geometry and cameras");
        }
        string baseline=Hash(archive);
        File.Move(img,img+".offline");bool missing=false;
        try{SaveSceneArchive(archive,false);}catch(IOException){missing=true;}
        Check(missing&&Hash(archive)==baseline,"a missing glTF texture fails export without replacing a previous archive");
        File.Move(img+".offline",img);
        Directory.Move(source,source+"-offline");string portable=Path.Combine(moved,"Portable hall.goprevispack");File.Move(archive,portable);
        LoadProjectFromPath(portable);await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        var loaded=_entries.Single(e=>e.Data.Id==obj.Data.Id);
        var textured=Descendants(loaded.Node).OfType<MeshInstance3D>().First(m=>m.Mesh!=null);
        var mat=textured.GetActiveMaterial(0) as BaseMaterial3D;
        using(var sample=mat?.AlbedoTexture?.GetImage())
            Check(sample!=null&&sample.GetPixel(0,0).G>.65f,"the moved archive restores the real texture with the source directory offline");
        Check(File.Exists(_cameras[0].Reference.Path)&&_entries.Single(e=>e.Data.Id==human.Data.Id).Node is RiggedActor&&
            File.Exists(_entries.Single(e=>e.Data.Id==human.Data.Id).Data.MotionClips[0].MotionPath),"the camera plate and BVH clip use local archive assets");
        SetTime(1);Check(Math.Abs(loaded.Node.Position.X-1.5)<.001&&_entries.Single(e=>e.Data.Id==fox.Data.Id).NativeTrack!.ClipCount>0,
            "editable animation and embedded native motions evaluate after reopening");
        Check(_projectPath==portable&&!_projectDirty&&_projectNameLabel!.TooltipText==portable,"opening the archive makes it the current clean document");
        AddObject("box",Vector3.Zero,"After reopening");SaveProject();LoadProjectFromPath(portable);
        Check(_entries.Any(e=>e.Data.Name=="After reopening")&&!_projectDirty,"Save updates the archive and the new edit reopens");
        string plain=Path.Combine(moved,"Working copy.goprevis");SaveTo(plain);LoadProjectFromPath(plain);
        Check(_entries.Single(e=>e.Data.Id==obj.Data.Id).Data.ModelPath!.Contains("Working copy.assets",StringComparison.Ordinal)&&
            File.Exists(_entries.Single(e=>e.Data.Id==human.Data.Id).Data.MotionClips[0].MotionPath),"Save As creates a plain project with an independent asset folder");
        GD.Print("SCENE_ARCHIVE_OK checks="+checks+" archive="+portable);
    }
}
