using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunLargeSceneHistoryCheck()
    {
        try
        {
            var project = System.Environment.GetEnvironmentVariable("GOPREVIS_TEST_PROJECT");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var timer = Stopwatch.StartNew();
            bool fixture = string.IsNullOrWhiteSpace(project);
            if (fixture)
            {
                string folder = Path.Combine(Path.GetTempPath(), "goprevis-history-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string modelPath = Path.Combine(folder, "test.glb");
                var model = new Node3D();
                var mesh = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(2,2,2) } };
                model.AddChild(mesh);
                using var importer = new GltfDocument();
                using var state = new GltfState();
                try
                {
                    if(importer.AppendFromScene(model, state) != Godot.Error.Ok || importer.WriteToFilesystem(state, modelPath) != Godot.Error.Ok)
                        throw new InvalidOperationException("Could not create model fixture.");
                    var data = new ProjectData();
                    data.Objects.Add(new ObjectData { Kind="imported", ModelPath=modelPath, Position=new float[]{8,3,4} });
                    data.Objects.Add(new ObjectData { Kind="imported", ModelPath=modelPath, Position=new float[]{15,3,4} });
                    Restore(data, folder);
                }
                finally { model.Free(); }
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                var hit = IntersectSceneRay(PhysicsRayQueryParameters3D.Create(new Vector3(8,10,4),new Vector3(8,0,4)));
                if(hit.Count == 0 || Math.Abs(hit["position"].AsVector3().Y-4) > .02)
                    throw new InvalidOperationException("First ray did not intersect the exact mesh after load.");
                var excluded = PhysicsRayQueryParameters3D.Create(new Vector3(8,10,4),new Vector3(8,0,4));
                excluded.Exclude = new Godot.Collections.Array<Rid> { hit["rid"].AsRid() };
                var ignored = IntersectSceneRay(excluded);
                if (ignored.Count != 0 && ignored["rid"].AsRid() == hit["rid"].AsRid())
                    throw new InvalidOperationException("Deferred picking ignored the exclusion list.");
                System.IO.File.Delete(modelPath);
                Directory.Delete(folder);
            }
            else LoadProjectFromPath(project!);
            GD.Print($"HISTORY_BENCH open_ms={timer.ElapsedMilliseconds} objects={_entries.Count}");
            var moving = _entries.First(e => e.Data.ModelPath != null);
            var id = moving.Data.Id;
            var instance = moving.Node.GetInstanceId();
            var before = Vector(moving.Data.Position);
            Select(moving);
            PushUndo();
            moving.Data.Position = Array3(before + Vector3.Up);
            SetTime(_time);
            timer.Restart();
            Undo();
            GD.Print($"HISTORY_BENCH undo_ms={timer.ElapsedMilliseconds}");
            if (!Vector(_entries.Single(e=>e.Data.Id==id).Data.Position).IsEqualApprox(before))
                throw new InvalidOperationException("Undo did not restore the transform.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            timer.Restart();
            Redo();
            GD.Print($"HISTORY_BENCH redo_ms={timer.ElapsedMilliseconds}");
            if (!Vector(_entries.Single(e=>e.Data.Id==id).Data.Position).IsEqualApprox(before+Vector3.Up))
                throw new InvalidOperationException("Redo did not restore the transform.");
            if (_entries.Single(e=>e.Data.Id==id).Node.GetInstanceId() != instance)
                throw new InvalidOperationException("Transform history reimported the model.");
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PushError("HISTORY_BENCH_FAILED " + ex); GetTree().Quit(1); }
    }
}

