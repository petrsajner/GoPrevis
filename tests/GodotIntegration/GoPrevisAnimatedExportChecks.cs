using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    async Task RunAnimatedExportChecksAndQuit()
    {
        string folder=Path.GetFullPath(ProjectSettings.GlobalizePath("res://output/animated-export-checks/run-"+Guid.NewGuid().ToString("N")[..10]));
        Directory.CreateDirectory(folder);
        int count=0;
        void Check(bool ok,string message){Require(ok,"Animated 3D export: "+message);count++;}
        try
        {
            var menu=Descendants(this).OfType<MenuButton>().Single(b=>b.Text=="File").GetPopup();
            var formats=menu.GetChildren().OfType<PopupMenu>().Single(p=>p.Name=="AnimatedSceneFormats");
            Check(formats.GetItemText(0).Contains(".blend")&&formats.GetItemText(1).Contains(".glb")&&formats.GetItemText(2).Contains(".gltf")&&formats.GetItemIndex(3)>=0,"the File menu exposes all three formats and the Blender executable setting");
            ClearObjects();ClearCameras();
            _fps=15;_duration=2;_scrub.MaxValue=2;
            var first=CreateCamera("Dolly",null,true);var second=CreateCamera("Reverse",null,false);
            var box=AddObject("box",Vector3.Zero,"Animated marble block");
            var pos=box.Data.PropertyAnimation.Channels["Transform.Position.X"]=new();
            PropertyCurveRuntime.Upsert(pos,0,0);PropertyCurveRuntime.Upsert(pos,1,2);
            first.Movement=new CameraMovementData{Mode="Orbit",Radius=5,OrbitDegrees=180,StartHeight=2,EndHeight=2,Duration=1.5,TargetId=box.Data.Id};
            var lens=first.PropertyAnimation.Channels["Lens"]=new();
            PropertyCurveRuntime.Upsert(lens,0,30);PropertyCurveRuntime.Upsert(lens,1,60);
            Select(box);SetTime(.4);
            var originalHash=ProjectContentHash();int history=_documentStore.UndoCount;
            string gltf=Path.Combine(folder,"editable-cameras.gltf");
            await WriteAnimatedSceneAsync(gltf);
            var doc=JsonNode.Parse(File.ReadAllText(gltf))!;
            var shot=doc["extras"]!["goprevis"]!;
            Check(shot["fps"]!.GetValue<int>()==15&&shot["frameCount"]!.GetValue<int>()==30,"the full shot preserves project frame rate and duration");
            Check(doc["cameras"]!.AsArray().Count==2&&shot["activeCameraNode"]!.GetValue<int>()>=0,"both cameras and the active camera identity travel");
            Check(doc["buffers"]![0]!["uri"]!.GetValue<string>().StartsWith("data:",StringComparison.Ordinal),"JSON glTF embeds its binary data");
            Check(doc["animations"]!.AsArray().Any(a=>a!["channels"]!.AsArray().Any(ch=>ch!["target"]!["path"]!.GetValue<string>()=="translation")),"the interchange timeline contains evaluated translation");
            Check(_time==.4 && _documentStore.UndoCount==history && _selected==box && ProjectContentHash()==originalHash,"export restores time, selection and document state");
            bool rejected=false;
            try{await WriteAnimatedSceneAsync(gltf);}catch(IOException){rejected=true;}
            Check(rejected,"a new export refuses an occupied filename without overwrite permission");
            byte[] original=File.ReadAllBytes(gltf);
            using(var token=new CancellationTokenSource())
            {
                token.Cancel();
                await WriteAnimatedSceneAsync(gltf,overwrite:true,cancellation:token.Token);
            }
            Check(File.ReadAllBytes(gltf).SequenceEqual(original)&&_animatedExportJob?.State=="cancelled"&&
                !_exportBusy&&Math.Abs(_time-.4)<1e-8,"cancelled overwrite retains the previous completed file and playhead");
            await RunAnimatedRigExportFixture(folder,Check);
            GD.Print($"ANIMATED_EXPORT_OK checks={count} output={folder}");GetTree().Quit(0);
        }
        catch(Exception ex){GD.PushError("ANIMATED_EXPORT_FAILED "+ex);GetTree().Quit(1);}
    }
}
