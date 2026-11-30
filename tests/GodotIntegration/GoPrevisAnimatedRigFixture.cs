using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    // Measure the evaluated vertices: a moving bone track on its own does not prove
    // that the exported mesh deforms, or that inverse bind matrices are correct.
    static IEnumerable<Vector3> AnimatedFixtureVertices(MeshInstance3D mesh)
    {
        var skin=mesh.Skin;
        var skeleton=mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton);
        var binds=Array.Empty<Transform3D>();
        if(skin!=null&&skeleton!=null)
        {
            binds=new Transform3D[skin.GetBindCount()];
            for(int i=0;i<binds.Length;i++)
            {
                string name=skin.GetBindName(i);int b=name.Length==0?skin.GetBindBone(i):skeleton.FindBone(name);
                if(b<0)throw new InvalidDataException("Unresolved exported skin binding: "+name);
                binds[i]=skeleton.GlobalTransform*skeleton.GetBoneGlobalPose(b)*skin.GetBindPose(i);
            }
        }
        for(int i=0;i<mesh.Mesh.GetSurfaceCount();i++)
        {
            var arrays=mesh.Mesh.SurfaceGetArrays(i);
            var vertices=arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if(binds.Length==0||arrays[(int)Mesh.ArrayType.Bones].VariantType==Variant.Type.Nil)
            {
                foreach(var vertex in vertices)yield return mesh.GlobalTransform*vertex;
                continue;
            }
            var bones=arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights=arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            int influences=bones.Length/vertices.Length;
            for(int v=0;v<vertices.Length;v++)
            {
                Vector3 result=Vector3.Zero;float total=0;
                for(int j=0;j<influences;j++)
                {
                    int k=v*influences+j;
                    if(weights[k]<=0)continue;
                    result+=weights[k]*(binds[bones[k]]*vertices[v]);total+=weights[k];
                }
                yield return total>0?result/total:mesh.GlobalTransform*vertices[v];
            }
        }
    }

    async Task RunAnimatedRigExportFixture(string folder,Action<bool,string> check)
    {
        var doc=Snapshot();string path=_projectPath;double previousTime=_time;
        var undo=_undo.ToArray();var redo=_redo.ToArray();
        string? selectedObject=_selected?.Data.Id,selectedCamera=_selectedCamera?.Id;
        bool auto=_autoKey,playing=_playing;
        Node3D? imported=null;
        try
        {
            StopHistoryPlayback();StopPoseEditing();ClearObjects();ClearCameras();_autoKey=false;
            _duration=2;_fps=12;_scrub.MaxValue=2;_scrub.Step=1.0/12;
            var camera=CreateCamera("Rig inspection",null,true);
            SetTime(0);
            var lens=camera.PropertyAnimation.Channels["Lens"]=new();
            PropertyCurveRuntime.Upsert(lens,0,28);PropertyCurveRuntime.Upsert(lens,1.5,52);
            var human=AddObject("actor",new Vector3(-1.5f,0,0),"Mocap performer");
            var motion=MotionCatalog.Find("human-walk-gesture")!;
            human.Data.MotionClips=new(){new(){MotionPath=MotionCatalog.MaterializeSource(motion),Name=motion.Name,
                Start=0,Duration=2,SourceScale=motion.SourceScale,SourceOffset=.17,Loop=true,InPlace=true,BlendIn=0}};
            var head=human.Data.PropertyAnimation.Channels["Pose.Bones.Head.Rotation.Y"]=new();
            PropertyCurveRuntime.Upsert(head,0,0);PropertyCurveRuntime.Upsert(head,1.5,40);
            var travel=human.Data.PropertyAnimation.Channels["Transform.Position.Z"]=new();
            PropertyCurveRuntime.Upsert(travel,0,0);PropertyCurveRuntime.Upsert(travel,1.5,-1);
            RebuildTrack(human);
            var fox=AddFox(new Vector3(1.5f,0,0),true);
            fox.Data.MotionClips[0].Start=0;fox.Data.MotionClips[0].Duration=2;RebuildTrack(fox);

            var performerSkeleton=Descendants(human.Node).OfType<Skeleton3D>().Single();
            var face=Descendants(performerSkeleton).OfType<MeshInstance3D>().Single(m=>m.Mesh is BoxMesh&&m.GetParent() is BoneAttachment3D att&&att.BoneName=="Head");
            var foxMesh=Descendants(fox.Node).OfType<MeshInstance3D>().First(m=>m.Skin!=null);
            int[] frames={0,3,8,17,23};
            var truth=new List<(int Frame,Vector3[] Face,Vector3[] Fox,float Lens)>();
            foreach(int frame in frames)
            {
                SetTime(frame/12.0);
                var attachment=(BoneAttachment3D)face.GetParent();
                var facialPose=performerSkeleton.GlobalTransform*performerSkeleton.GetBoneGlobalPose(attachment.BoneIdx)*face.Transform;
                var vertices=face.Mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var facePoints=vertices.Select(v=>facialPose*v).Distinct().ToArray();
                var animalPoints=AnimatedFixtureVertices(foxMesh).ToArray();
                var probes=Enumerable.Range(0,9).Select(i=>animalPoints[(animalPoints.Length-1)*i/8]).ToArray();
                truth.Add((frame,facePoints,probes,camera.Rig.FocalLengthMm));
            }
            check(truth[0].Face[0].DistanceTo(truth[3].Face[0])>.1f&&
                truth[0].Fox.Zip(truth[1].Fox).Max(p=>p.First.DistanceTo(p.Second))>.001f,
                "The rig fixture contains moving human and native animal geometry");
            Directory.CreateDirectory(folder);
            string destination=Path.Combine(folder,"rig-motion.glb");
            File.WriteAllText(Path.Combine(folder,"rig-truth.json"),JsonSerializer.Serialize(new {
                fps=12,duration=2, activeCamera="Rig inspection", human="Mocap performer", animal=fox.Data.Name,
                samples=truth.Select(t=>new{frame=t.Frame,time=t.Frame/12.0,lens=t.Lens,
                    face=t.Face.Select(Array3),fox=t.Fox.Select(Array3)})
            }));
            await WriteAnimatedSceneAsync(destination,null,true);

            using var reader=new GltfDocument();using var state=new GltfState();
            check(reader.AppendFromFile(destination,state)==Godot.Error.Ok,"The animated rig fixture parses as a standalone GLB");
            imported=(Node3D)reader.GenerateScene(state,12);AddChild(imported);
            var skeletons=Descendants(imported).OfType<Skeleton3D>().ToArray();
            var weighted=Descendants(imported).OfType<MeshInstance3D>().Where(n=>n.Mesh!=null&&n.Skin!=null).ToArray();
            check(skeletons.Length>=2&&weighted.Length>=2,"Both the procedural humanoid and native fox have armatures and weighted geometry");
            var player=Descendants(imported).OfType<AnimationPlayer>().Single();
            var shot=player.GetAnimationList().Single(n=>n!="RESET");player.Play(shot);
            float worstFace=0,worstFox=0;
            foreach(var sample in truth)
            {
                player.Seek(sample.Frame/12.0,true);player.Advance(0);
                var verts=weighted.SelectMany(AnimatedFixtureVertices).ToArray();
                float Error(Vector3[] p)=>p.Max(point=>Mathf.Sqrt(verts.Min(v=>v.DistanceSquaredTo(point))));
                worstFace=Math.Max(worstFace,Error(sample.Face));worstFox=Math.Max(worstFox,Error(sample.Fox));
            }
            check(worstFace<.004f&&worstFox<.004f,
                $"Reimported vertices match the evaluated mocap, additive head correction, travel and animal motion (human {worstFace:0.00000} m, fox {worstFox:0.00000} m)");
        }
        finally
        {
            imported?.Free();Restore(doc,"");_projectPath=path;SetTime(previousTime);RestoreInteractionSelection(selectedObject,selectedCamera);
            _autoKey=auto;SetPlaying(playing);_undo.Clear();_redo.Clear();
            foreach(var item in undo.Reverse())_undo.Push(item);foreach(var item in redo.Reverse())_redo.Push(item);
        }
    }
}
