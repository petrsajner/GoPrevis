using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>A stand-in for Marvin and its model server.</summary>
    sealed class FakeMarvin : HttpMessageHandler
    {
        public string State = "ready", Error = ""; public bool Closed, Older, Busy, Vision = true, LoadFails; public int Autostarts, Polls; public string? Place = "http://127.0.0.1:7860";
        public Func<int, JsonObject, (int Status, string Body)?> Answer = (_, _) => null; public readonly List<(JsonObject Body, bool Authorized)> Requests = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            await Task.Yield(); string url = request.RequestUri!.ToString(), path = request.RequestUri.AbsolutePath; bool model = url.StartsWith("http://127.0.0.1:8080/", StringComparison.Ordinal);
            if (Closed || !model && !url.StartsWith(Place + "/", StringComparison.Ordinal)) throw new HttpRequestException("refused");
            HttpResponseMessage Reply(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (path == "/v1/chat/completions")
            {
                Requests.Add((JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellation))!.AsObject(), request.Headers.Authorization != null));
                var (status, body) = Answer(Requests.Count, Requests[^1].Body) ?? throw new HttpRequestException("connection reset"); return Reply(status, body);
            }
            if (path == "/v1/models") return Reply(200, """{"data":[{"id":"local-model","meta":{"n_ctx":262144}}]}""");
            if (path == "/api/runtime/autostart") { Autostarts++; if (LoadFails) { State = "failed"; Error = "Not enough memory."; } else { State = "loading"; Polls = 0; } return Reply(200, "{}"); }
            if (State == "loading" && ++Polls > 2) State = "ready";
            if (path == "/api/assistant" && !Older)
                return Reply(200, new JsonObject
                {
                    ["schema"] = "marvin.assistant/1", ["status"] = State, ["error"] = Error, ["busy"] = Busy, ["base_url"] = "http://127.0.0.1:8080/v1",
                    ["model"] = State != "ready" ? null : new JsonObject { ["id"] = "local-model", ["name"] = "Test Model", ["context"] = 131072, ["vision"] = Vision, ["tools"] = true,
                        ["thinking"] = JsonNode.Parse("""{"xhigh":{"temperature":1.0,"chat_template_kwargs":{"reasoning_effort":"xhigh"}},"medium":{"chat_template_kwargs":{"reasoning_effort":"medium"}},"low":{"chat_template_kwargs":{"reasoning_effort":"low"}},"off":{"chat_template_kwargs":{"enable_thinking":false}}}""") }
                }.ToJsonString());
            if (path == "/api/runtime") return Reply(200, new JsonObject { ["status"] = State == "ready" ? "running" : "down", ["switch"] = new JsonObject { ["status"] = State == "loading" ? "starting" : "idle", ["error"] = Error } }.ToJsonString());
            return Reply(404, """{"detail":"Not Found"}""");
        }
    }

    async Task RunMarvinChecksAndQuit()
    {
        int checks = 0, code = 1; void Check(bool ok, string note) { Require(ok, "Marvin: " + note); checks++; GD.Print("PASS Marvin: " + note); }
        async Task Settle(int frames = 6) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string folder = ProjectSettings.GlobalizePath("res://output/marvin-checks"); Directory.CreateDirectory(folder); var none = CancellationToken.None;
        var before = File.Exists(AiSettingsPath) ? File.ReadAllBytes(AiSettingsPath) : null;
        try
        {
            var fake = new FakeMarvin(); _marvin = new MarvinConnection(fake); _aiService = new AiDirectorClient(fake);
            // What is found and how it is told.
            var status = await _marvin.ReadAsync("", none); var model = status.Model!;
            Check(status.State == MarvinState.Ready && model.Name == "Test Model" && model.Context == 131072 && MarvinConnection.Line(status) == "Marvin · Test Model · ready on this computer, no cost", "a running model is described with its name");
            Check(model.ThinkingFields("quick").ToJsonString().Contains("\"low\"") && model.ThinkingFields("thorough").ToJsonString().Contains("medium") && model.ThinkingFields("maximum").ToJsonString().Contains("xhigh"), "each length of thinking uses a level the model has");
            fake.Place = "http://127.0.0.1:7862"; Check((await _marvin.ReadAsync("", none)).State == MarvinState.Ready, "Marvin is found on the next free port"); 
            Check((await _marvin.ReadAsync("127.0.0.1:7862/", none)).State == MarvinState.Ready && (await _marvin.ReadAsync("http://127.0.0.1:7999", none)).State == MarvinState.NotRunning, "a typed address is used as it is meant"); fake.Place = "http://127.0.0.1:7860";
            fake.Older = true; status = await _marvin.ReadAsync("", none); Check(status.State == MarvinState.Ready && status.Model!.Url == "http://127.0.0.1:8080/v1" && status.Model.Context == 262144 && status.Model.ThinkingFields("thorough").Count == 0 && status.Model.ThinkingFields("quick")["reasoning_effort"]!.ToString() == "low", "Marvin 1.29 without the description still serves its model"); fake.Older = false;
            fake.State = "off"; var told = new List<string>(); model = await _marvin.ReadyAsync("", told.Add, none, 5); Check(fake.Autostarts == 1 && model.Name == "Test Model" && told.Any(t => t.Contains("loading the model")), "a Marvin without a model loads its last one and the shot waits for it");
            fake.State = "off"; fake.LoadFails = true; string failure = ""; try { await _marvin.ReadyAsync("", _ => { }, none, 5); } catch (InvalidOperationException error) { failure = error.Message; } Check(failure.Contains("Not enough memory."), "a model that does not load says why"); fake.LoadFails = false; fake.State = "ready"; fake.Error = "";

            Check(AiAssetDetails("cmu-07-01").Contains("\"kind\":\"motion\""), "details of a motion found in the library are answered");

            // The window.
            _aiSettings = new AiConnectionSettings(); await OpenAiDirectorAsync(); await Settle(); Check(!_aiThinking.Visible, "the length of thinking is offered for the local model only");
            int local = Enumerable.Range(0, _aiModelChoice.ItemCount).Single(i => _aiModelChoice.GetItemText(i) == "Local · Marvin"); _aiModelChoice.Select(local); _aiModelChoice.EmitSignal(OptionButton.SignalName.ItemSelected, (long)local); await Settle(12);
            Check(AiSettings.IsLocal && _aiThinking.Visible && !_aiBuild.Disabled && _aiConnectionStatus.Text.Contains("Test Model · ready"), "Local · Marvin is chosen without a key and shows the running model");
            if (DisplayServer.GetName() != "headless") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "director.png")); }
            _aiThinking.Select(0); _aiThinking.EmitSignal(OptionButton.SignalName.ItemSelected, 0L); Check(AiConnectionSettings.Load(AiSettingsPath) is { IsLocal: true, MarvinThinking: "quick" }, "the model and the length of thinking are remembered");
            await OpenAiConnectionAsync(); await Settle(); Check(_aiMarvinAddress.Visible && !_aiKeyInput.Visible && !_aiSpendingRow.Visible && _aiConnectionDialog!.Title.Contains("Marvin"), "the connection asks for an address instead of a key and a budget");
            if (DisplayServer.GetName() != "headless") { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, "connection.png")); }
            _aiMarvinAddress.Text = "127.0.0.1:7860/"; Descendants(_aiConnectionDialog!).OfType<Button>().Single(b => b.Text == "Save connection").EmitSignal(BaseButton.SignalName.Pressed); await Settle(); Check(AiConnectionSettings.Load(AiSettingsPath).MarvinAddress == "http://127.0.0.1:7860", "the address is saved complete");

            // A whole shot through the window: waiting for a turn, a broken call, a wrong type, Marvin closed in the middle, and Resume.
            new AiGenerationSession { Provider = "openrouter", Model = "openai/gpt-6-luna", Prompt = "Kept", Status = "Paused" }.Save(AiSessionPath);
            fake.Closed = true; _aiPrompt.Text = "A walking person"; _aiModeChoice.Select(1); await BuildAiShot(); Check(_aiResult.Text == MarvinConnection.NotRunningText && AiGenerationSession.Load(AiSessionPath)!.Prompt == "Kept" && !_aiBusy, "without Marvin the window says so and the paused request stays"); fake.Closed = false;
            var plan = JsonSerializer.SerializeToNode(AiFixturePlan(), AiDirectorClient.Json)!; string review = ""; bool waited = false;
            string Reply(string name, string arguments) { var body = FixtureTool(name, new JsonObject()); body["choices"]![0]!["message"]!["tool_calls"]![0]!["function"]!["arguments"] = arguments; body["usage"]!["cost"] = null; return body.ToJsonString(); }
            fake.Answer = (round, body) =>
            {
                if (round == 2) waited = _aiProgress.Text.Contains("waiting for its turn");
                return round switch
                {
                    1 => (503, """{"error":{"code":"request_queue_timeout","message":"inference request expired while waiting for admission"}}"""),
                    2 => (200, Reply("stage_scene_changes", "{\"summary\": \"cut")),
                    3 => (200, Reply("stage_scene_changes", "{\"objects\":\"none\"}")),
                    4 => (200, Reply("inspect_scene_plan", plan.ToJsonString())),
                    _ => null
                };
            };
            await BuildAiShot(); Check(waited, "a model busy elsewhere is waited for");
            Check(fake.Requests[2].Body["messages"]!.AsArray()[^1]!["content"]!.ToString().Contains("could not be read") && fake.Requests[3].Body["messages"]!.AsArray()[^1]!["content"]!.ToString().Contains("error"), "a broken call and a wrong value go back to the model for correction");
            Check(_aiSession!.Status == "Paused" && _aiResult.Text.Contains("Marvin stopped answering") && _aiSession.Requests == 3 && !_aiResume.Disabled, "Marvin closed in the middle pauses the request and says why");
            Check(fake.Requests.All(r => !r.Authorized && r.Body["model"]!.ToString() == "local-model" && r.Body["chat_template_kwargs"]!["reasoning_effort"]!.ToString() == "low" && r.Body["reasoning"] == null), "requests carry no key and the chosen length of thinking");
            Check(fake.Requests[4].Body.ToJsonString().Contains("\"image_url\""), "the model gets the rendered previews");
            review = _aiSession.Reviewed.Keys.Single(); fake.Vision = false; int resumed = fake.Requests.Count; _aiThinking.Select(2); _aiThinking.EmitSignal(OptionButton.SignalName.ItemSelected, 2L);
            fake.Answer = (round, _) => (200, round == resumed + 1 ? Reply("assess_preview", new JsonObject { ["planId"] = review, ["decision"] = "Accept", ["notes"] = "The person is in the frame for the whole shot." }.ToJsonString()) : Reply("apply_scene_plan", new JsonObject { ["planId"] = review }.ToJsonString()));
            await BuildAiShot(true); var second = fake.Requests[resumed].Body.ToJsonString();
            Check(_aiLastResult != null && _aiSession!.Status == "Completed" && _entries.Count > 0, "Resume finishes the shot with whatever model Marvin runs then: " + _aiResult.Text.Split('\n')[0]);
            Check(!second.Contains("\"image_url\"") && second.Contains("Judge by the captions") && second.Contains("\"xhigh\""), "a model without vision gets the captions and measurements instead of images");
            Check(_aiResult.Text.Contains("on this computer, no cost") && !_aiResult.Text.Contains('$'), "the result shows no price"); _aiDialog!.Hide();
            GD.Print("MARVIN_OK checks=" + checks); code = 0;
        }
        catch (Exception error) { GD.PushError("MARVIN_FAILED " + error); }
        finally { if (before == null) File.Delete(AiSettingsPath); else File.WriteAllBytes(AiSettingsPath, before); }
        GetTree().Quit(code);
    }

    /// <summary>A new scene and a small edit with the model of a running Marvin. Costs nothing; takes minutes.</summary>
    async Task RunMarvinLiveAndQuit()
    {
        string folder = ProjectSettings.GlobalizePath("res://output/marvin-live/run-" + DateTime.Now.ToString("HHmmss")); Directory.CreateDirectory(folder); int code = 1; var before = File.Exists(AiSettingsPath) ? File.ReadAllBytes(AiSettingsPath) : null;
        try
        {
            string thinking = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--thinking=", StringComparison.Ordinal))?[11..] ?? MarvinConnection.Quick;
            _aiSettings = new AiConnectionSettings { ProfileId = AiConnectionSettings.LocalProfile, MarvinThinking = thinking }; await OpenAiDirectorAsync(); await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout); GD.Print("LIVE " + _aiConnectionStatus.Text);
            // --only=edit changes the opening scene instead of a new one.
            string only = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--only=", StringComparison.Ordinal))?[7..] ?? "";
            foreach (var (name, mode, prompt) in new[] {
                ("new", 1, "A new scene, 6 seconds. A small room with two walls, a table with a cup on it and a chair. A man walks from the back of the room to the table and stops there. Edit it as two shots: first a wide shot of the room, then a closer shot of the man arriving at the table, with his head in the picture."),
                ("edit", 0, "Make the table 20 percent wider and paint it dark red. Change nothing else.") }.Where(step => only == "" || step.Item1 == only))
            {
                _aiModeChoice.Select(mode); _aiPrompt.Text = prompt; _aiLastResult = null; var clock = System.Diagnostics.Stopwatch.StartNew(); await BuildAiShot();
                GD.Print($"LIVE {name} {thinking} {clock.Elapsed.TotalSeconds:0} s · {_aiResult.Text.Replace("\n", " | ")}"); if (_aiLastResult == null) throw new InvalidOperationException("The " + name + " shot was not finished."); _aiDialog!.Hide();
                foreach (var shot in _shots) { SetActiveCamera(shot.CameraId); SetTime((shot.Start + shot.End) / 2); if (!_pilot) TogglePilot(); for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, $"{name}-{_shots.IndexOf(shot) + 1}.png")); }
                await OpenAiDirectorAsync();
            }
            code = 0;
        }
        catch (Exception error) { GD.PushError("LIVE_FAILED " + error); }
        finally { if (before == null) File.Delete(AiSettingsPath); else File.WriteAllBytes(AiSettingsPath, before); }
        GD.Print("LIVE folder " + folder); GetTree().Quit(code);
    }
}
