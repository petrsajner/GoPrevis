using Godot;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    static JsonObject VisualToolReply(string provider, params (string Name, JsonNode Args)[] calls)
    {
        var parts = new JsonArray();
        foreach (var (name, args) in calls)
        {
            string id = Guid.NewGuid().ToString("N");
            if (provider == "gemini")
                parts.Add(new JsonObject { ["functionCall"] = new JsonObject { ["id"]=id, ["name"]=name, ["args"]=args } });
            else if (provider == "openai")
                parts.Add(new JsonObject { ["type"]="function_call", ["call_id"]=id, ["name"]=name, ["arguments"]=args.ToJsonString() });
            else
                parts.Add(new JsonObject { ["id"]=id, ["type"]="function", ["function"]=new JsonObject { ["name"]=name, ["arguments"]=args.ToJsonString() } });
        }
        if (provider == "gemini") return new() { ["candidates"] = new JsonArray(new JsonObject { ["content"] = new JsonObject { ["role"]="model", ["parts"]=parts } }) };
        if (provider == "openai") return new() { ["output"]=parts };
        return new() { ["choices"]=new JsonArray(new JsonObject { ["message"]=new JsonObject { ["role"]="assistant", ["tool_calls"]=parts } }) };
    }

    async Task RunAiVisualContractChecks()
    {
        int checks=0;
        void Check(bool value,string message) { Require(value,"Visual AI contract: "+message);checks++; }
        const string payload="iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg==";
        const string pixel="data:image/png;base64,"+payload;
        var profileSchema=AiToolSchema.For(typeof(AiExtrusionProfile))["properties"]!;
        Check(profileSchema["outline"]!["items"]!["items"]!["type"]!.ToString()=="number"
            && profileSchema["materialSurface"]!["anyOf"]!.AsArray().Select(t=>t!["type"]!.ToString()).SequenceEqual(new[]{"integer","null"}),
            "extrusions describe a numeric outline and a nullable material surface index");

        foreach(string provider in new[]{"openrouter","openai","gemini"})
        {
            var connection=new AiDirectorConnection(provider,provider=="gemini"?"gemini-3.8-flash":provider=="openai"?"gpt-6-luna":"openai/gpt-6-luna","fixture-only-not-a-real-key");
            var plan=AiFixturePlan();
            var handler=new AiFixtureHandler();
            int rehearsals=0,views=0,objectReads=0;
            JsonObject PlanId()=>new(){["planId"]="review-1"};
            JsonObject Assessment()=>new(){["planId"]="review-1",["decision"]="Accept",["notes"]="I inspected the chronological preview frames and the actor's stepping and camera composition are coherent."};
            handler.Reply=(request,body,round)=>
            {
                JsonNode history=body[provider=="gemini"?"contents":provider=="openai"?"input":"messages"]!;
                string transcript=history.ToJsonString();
                if(round==1)
                {
                    var viewSchema=AiToolSchema.Inspection("inspect_view");
                    Check(body.ToJsonString().Contains("inspect_view",StringComparison.Ordinal)
                        && viewSchema["properties"]!["time"]!["anyOf"]!.AsArray().Any(x=>x!["type"]!.ToString()=="null"),
                        provider+" offers the inspection schema with nullable optional fields");
                    return VisualToolReply(provider,("inspect_view",new JsonObject{["mode"]="reverse_camera",["time"]=0,["focusPart"]=null}),
                        ("inspect_object",new JsonObject{["id"]="wall",["limit"]=null}));
                }
                if(round==2)
                {
                    // Inspect the wire format, not just the fixture's return value.
                    string type=provider=="gemini"?"inlineData":provider=="openai"?"input_image":"image_url";
                    Check(transcript.Contains(type,StringComparison.Ordinal)&&transcript.Split(payload,StringSplitOptions.None).Length==2
                        &&transcript.Contains("View 1",StringComparison.Ordinal)&&transcript.Contains("gold molding",StringComparison.Ordinal),
                        provider+" receives the current image exactly once plus the mesh report after resuming");
                    return VisualToolReply(provider,("stage_scene_changes",JsonSerializer.SerializeToNode(plan,AiDirectorClient.Json)!),
                        ("inspect_view",new JsonObject{["mode"]="top",["source"]="draft"}));
                }
                if(round==3)
                {
                    Check(transcript.Contains("View 2",StringComparison.Ordinal)&&transcript.Split(payload,StringSplitOptions.None).Length==3,
                        provider+" receives a rendered draft image before rehearsing the film camera");
                    return VisualToolReply(provider,("inspect_staged_scene",new JsonObject()),("assess_preview",Assessment()));
                }
                if(round==4)
                {
                    Check(transcript.Contains("Wait for the rendered images",StringComparison.Ordinal)&&transcript.Contains("Chronological render frames",StringComparison.Ordinal),
                        provider+" cannot assess images requested in the same response");
                    return VisualToolReply(provider,("apply_scene_plan",PlanId()));
                }
                if(round==5)
                {
                    Check(transcript.Contains("Assess the actual rendered preview",StringComparison.Ordinal),provider+" refuses a commit before visual assessment");
                    return VisualToolReply(provider,("assess_preview",Assessment()));
                }
                return VisualToolReply(provider,("apply_scene_plan",PlanId()));
            };
            using var client=new AiDirectorClient(handler);
            Task<string> Read(string name, JsonObject args)
            {
                if(name!="inspect_object")return AiReadTool(name,args);
                objectReads++;
                Check(args["id"]!.ToString()=="wall"&&!args.ContainsKey("limit"),provider+" passes only supplied inspection parameters");
                return Task.FromResult("{\"part\":\"gold molding\"}");
            }
            Task<AiPreviewImage> View(JsonObject args,AiScenePlan? draft,CancellationToken token)
            {
                views++;
                Check(views==1 ? draft==null&&args["time"]!.GetValue<int>()==0&&!args.ContainsKey("focusPart") :
                      draft?.Objects.Count==plan.Objects.Count&&!args.ContainsKey("source"),provider+" dispatches the requested scene and view");
                return Task.FromResult(new AiPreviewImage("View "+views,pixel));
            }
            Task<AiVisualReview> Preview(AiScenePlan proposal,CancellationToken token)
            {
                rehearsals++;
                var visual=new AiVisualReview{Summary="Actual-render fixture"};
                visual.Images.Add(new("Chronological render frames",pixel));
                return Task.FromResult(visual);
            }
            var session=new AiGenerationSession();
            using var pause=new CancellationTokenSource();
            string? saved=null;
            try
            {
                await client.GenerateAsync(connection,"Extend the room behind the camera","{}",Read,p=>{_=CompileAiPlan(p,true);},_=>{},
                    pause.Token,Preview,session,s=>
                    {
                        if(s.RenderedImages.Count==1&&s.NextTool==1&&saved==null)
                        {saved=JsonSerializer.Serialize(s);pause.Cancel();}
                    },inspectView:View);
            }
            catch(OperationCanceledException) when(pause.IsCancellationRequested){}
            Check(saved!=null&&handler.Requests==1,provider+" checkpoints the image mid-response");
            var restored=JsonSerializer.Deserialize<AiGenerationSession>(saved!)!;
            var result=await client.GenerateAsync(connection,"Extend the room behind the camera","{}",Read,p=>{_=CompileAiPlan(p,true);},
                _=>{},CancellationToken.None,Preview,restored,inspectView:View);
            Check(views==2&&objectReads==1&&rehearsals==1&&result.Requests==6
                &&result.VerifiedOperations.Any(op=>op.StartsWith("Visual rehearsal:",StringComparison.Ordinal)),
                provider+" completes the edit without recapturing a paid turn or inspection on resume");
        }
        if(DisplayServer.GetName()!="headless")
        {
            var source=_entries.Single(e=>e.Data.Id=="ai-chair");
            var sourceMesh=AgentMeshes(source).First(mesh=>mesh.IsVisibleInTree());
            string meshPath=source.Node.GetPathTo(sourceMesh).ToString();
            var plan=new AiScenePlan{Objects=new(){
                new(){Id="new-chair-trim",SourceObjectId=source.Data.Id,SourcePart=meshPath,Position=new[]{1f,2f,3f}},
                new(){Id="pyramidal-roof",Geometry=new(){
                    Vertices=new[]{new[]{-1f,0f,-1f},new[]{1f,0f,-1f},new[]{1f,0f,1f},new[]{-1f,0f,1f},new[]{0f,1f,0f}},
                    Triangles=new[]{0,1,2,0,2,3,0,4,1,1,4,2,2,4,3,3,4,0},
                    MaterialObjectId=source.Data.Id,MaterialPart=meshPath,MaterialSurface=0}},
                new(){Id="animated-door-leaf",Profile=new(){Outline=new[]{new[]{0f,0f}, new[]{1f,0f}, new[]{1f,2f}, new[]{0f,2f}},Depth=.12f,
                    MaterialObjectId=source.Data.Id,MaterialPart=meshPath,MaterialSurface=0},
                    Keys=new(){new(){Channel="Rotation",Time=0,Value=new float[3]},new(){Channel="Rotation",Time=1,Value=new[]{0f,70f,0f}}}}}};
            string before=StableAiSceneSignature();int undo=_undo.Count,redo=_redo.Count;double time=_time;
            var doc=CompileAiPlan(plan,false);
            Check(doc.Objects.Single(o=>o.Id=="new-chair-trim").Kind=="imported"&&doc.Objects.Single(o=>o.Id=="animated-door-leaf").TransformAnimation.Rotation.Count==2,
                "Director compiles a scene-derived part and a material-matched extruded door with its own rotation keys");
            Check(System.IO.File.Exists(doc.Objects.Single(o=>o.Id=="pyramidal-roof").ModelPath),
                "Director creates a portable nonplanar mesh from local vertices, face indices and a measured material");
            var ambiguous=AiClone(plan.Objects.Single(o=>o.Id=="pyramidal-roof"));
            ambiguous.Profile=plan.Objects.Single(o=>o.Profile!=null).Profile;bool rejected=false;
            try{CompileAiPlan(new(){Objects=new(){ambiguous}},false);}catch(ArgumentException){rejected=true;}
            Check(rejected,"Director rejects competing mesh and profile definitions for the same new object");
            bool restricted=false;
            try{CompileAiPlan(plan,true);}catch(ArgumentException){restricted=true;}
            Check(restricted,"New scene cannot copy objects from the previous shot");
            bool originalMode=_aiReplaceScene;_aiReplaceScene=false;AiPreviewImage view;
            try{view=await InspectAiView(new(){["mode"]="front",["focusId"]="animated-door-leaf",["width"]=256},plan,CancellationToken.None);}
            finally{_aiReplaceScene=originalMode;}
            Check(view.DataUrl.StartsWith("data:image/png;base64,",StringComparison.Ordinal)&&StableAiSceneSignature()==before
                &&_undo.Count==undo&&_redo.Count==redo&&_time==time&&!_entries.Any(e=>e.Data.Id=="animated-door-leaf"),
                "a real extra draft viewpoint renders temporary geometry and restores the scene, playhead and history");
        }
        GD.Print("AI_VISUAL_CONTRACT_OK checks="+checks);
    }
}
