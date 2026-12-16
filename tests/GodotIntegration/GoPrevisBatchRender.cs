using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Renders a list of shots from one project with the same export as the Export shot dialog.
/// Start with <c>--batch-render-test --batch-render=&lt;plan.json&gt;</c>. The plan names the project and groups of jobs:
/// <code>{"project":"…/scene.goprevis","minimized":true,"groups":[{"name":"day","edits":[…apply_edits operations…],
/// "jobs":[{"name":"01","cameraId":"…","start":0,"end":20,"width":1424,"height":800,"fps":24,"output":"…/new-folder"}]}]}</code>
/// Each group reopens the project and applies its edits to the live document only; nothing is saved.
/// A job that fails is written to the log and the run goes on with the next one. The log is
/// <c>&lt;plan&gt;.log.jsonl</c>, one JSON line per group and job. A job line carries <c>view</c>: the camera position
/// and forward direction at each whole second, <c>[time,px,py,pz,fx,fy,fz]</c>.</summary>
public partial class GoPrevisApp
{
    async Task RunBatchRenderAndQuit()
    {
        int failed;
        try{failed=await RenderBatch();}
        catch(Exception e){GD.PushError("BATCH_RENDER_FAILED "+e);GetTree().Quit(1);return;}
        GD.Print("BATCH_RENDER_DONE failed="+failed);GetTree().Quit(failed==0?0:2);
    }

    async Task<int> RenderBatch()
    {
        string file=OS.GetCmdlineUserArgs().FirstOrDefault(a=>a.StartsWith("--batch-render=",StringComparison.Ordinal))?[15..]
            ??throw new ArgumentException("Pass --batch-render=<plan.json>.");
        file=Path.GetFullPath(file);
        var plan=JsonNode.Parse(File.ReadAllText(file)) as JsonObject??throw new InvalidDataException("The batch plan is not a JSON object.");
        string project=plan["project"]?.GetValue<string>()??throw new InvalidDataException("The batch plan names no project.");
        string log=Path.ChangeExtension(file,".log.jsonl");
        void Log(object row){File.AppendAllText(log,JsonSerializer.Serialize(row)+"\n");}
        async Task Settle(int frames=8){for(int i=0;i<frames;i++)await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);}
        if(plan["minimized"]?.GetValue<bool>()??false)GetWindow().Mode=Window.ModeEnum.Minimized;
        int failed=0;
        foreach(var groupNode in plan["groups"] as JsonArray??throw new InvalidDataException("The batch plan has no groups."))
        {
            if(groupNode is not JsonObject group){failed++;Log(new{ok=false,error="A group is not a JSON object."});continue;}
            string groupName=group["name"]?.GetValue<string>()??"";
            var jobs=group["jobs"] as JsonArray??new JsonArray();
            var opened=Stopwatch.StartNew();
            try
            {
                LoadProjectFromPath(project);SetTime(0);await Settle();
                if(group["edits"] is JsonArray {Count: >0} edits)
                    McpEdit(new JsonObject{["expectedRevision"]=McpDocumentRevision(),["operations"]=edits.DeepClone()},CancellationToken.None);
                await Settle();
                Log(new{group=groupName,ok=true,objects=_entries.Count,cameras=_cameras.Count,duration=_duration,seconds=Math.Round(opened.Elapsed.TotalSeconds,2)});
            }
            catch(Exception e)
            {
                failed+=Math.Max(1,jobs.Count);Log(new{group=groupName,ok=false,error=e.Message,skippedJobs=jobs.Count});
                GD.PushError("BATCH_RENDER_GROUP_FAILED "+groupName+" "+e.Message);continue;
            }
            foreach(var jobNode in jobs)
            {
                string name="";var watch=Stopwatch.StartNew();
                try
                {
                    var job=jobNode as JsonObject??throw new InvalidDataException("A job is not a JSON object.");
                    name=job["name"]?.GetValue<string>()??"";
                    string outDir=job["output"]?.GetValue<string>()??throw new InvalidDataException("The job names no output folder.");
                    var passes=new JsonArray("color");
                    if(job["depth"]?.GetValue<bool>()??false)passes.Add("depth");
                    var specJob=new JsonObject
                    {
                        ["id"]=string.IsNullOrWhiteSpace(name)?"shot":name,
                        ["cameraId"]=job["cameraId"]?.GetValue<string>()??ActiveCameraId,
                        ["outputDirectory"]=outDir,
                        ["width"]=job["width"]?.GetValue<int>()??ProjectResolution.X,
                        ["height"]=job["height"]?.GetValue<int>()??ProjectResolution.Y,
                        ["fps"]=job["fps"]?.GetValue<int>()??_fps,
                        ["start"]=job["start"]?.GetValue<double>()??0,
                        ["end"]=job["end"]?.GetValue<double>()??_duration,
                        ["passes"]=passes,
                        ["exportMp4"]=job["mp4"]?.GetValue<bool>()??true,
                        ["exportPng"]=job["png"]?.GetValue<bool>()??false,
                        ["cameraSamples"]=true
                    };
                    var planArgs=new JsonObject
                    {
                        ["outputDirectory"]=outDir,
                        ["overwrite"]=job["overwrite"]?.GetValue<bool>()??false,
                        ["jobs"]=new JsonArray(specJob)
                    };
                    // Where the camera stands and looks at each whole second, so the caller can compare the render with its plan.
                    var view=new System.Collections.Generic.List<double[]>();
                    string camId=specJob["cameraId"]!.GetValue<string>();
                    double startS=specJob["start"]!.GetValue<double>(),endS=specJob["end"]!.GetValue<double>();
                    if(_cameras.FirstOrDefault(c=>c.Id==camId) is {} shotCamera)
                        for(double t=startS;t<=endS+1e-9;t+=1)
                        {
                            Vector3 p=CameraBasePosition(shotCamera,t),f=CameraBaseRotation(shotCamera,t)*Vector3.Forward;
                            view.Add(new[]{Math.Round(t,3),Math.Round(p.X,3),Math.Round(p.Y,3),Math.Round(p.Z,3),Math.Round(f.X,4),Math.Round(f.Y,4),Math.Round(f.Z,4)});
                        }
                    var (batchState,batchSpecs)=PlanBatchRender(planArgs);
                    await ExecuteBatchRenderAsync(batchState,batchSpecs,CancellationToken.None);
                    var item=batchState.Items[0];
                    if(item.State!="completed")throw new InvalidOperationException(item.Error??"Batch render item failed.");
                    double seconds=watch.Elapsed.TotalSeconds;
                    Log(new{group=groupName,job=name,ok=true,frames=item.CompletedFrames,seconds=Math.Round(seconds,2),framesPerSecond=Math.Round(item.CompletedFrames/Math.Max(seconds,1e-6),2),directory=item.OutputDirectory,view});
                    GD.Print("BATCH_RENDER_JOB_OK "+name+" frames="+item.CompletedFrames+" seconds="+seconds.ToString("0.0"));
                }
                catch(Exception e)
                {
                    failed++;Log(new{group=groupName,job=name,ok=false,seconds=Math.Round(watch.Elapsed.TotalSeconds,2),error=e.Message});
                    GD.PushError("BATCH_RENDER_JOB_FAILED "+name+" "+e.Message);
                }
            }
        }
        return failed;
    }
}
