using Godot;
using GoPrevis.Mcp;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>What one client call over the editor's pipe came back with.</summary>
    sealed record McpCheckAnswer(JsonElement? Result, string? Error, bool ClosedWithoutAnswer, double Seconds);

    async Task RunMcpEndpointChecksAndQuit()
    {
        int count = 0;
        void Check(bool passed, string description) { Require(passed, "MCP endpoint: " + description); count++; }
        try
        {
            await RunMcpOverdueRequestChecks(Check);
            await RunMcpHttpEndpointChecks(Check);
            bool renderer = DisplayServer.GetName() != "headless";
            if (renderer) await RunMcpMinimizedWindowChecks(Check);
            GD.Print($"MCP_ENDPOINT_OK checks={count}" + (renderer ? "" : " (minimized-window rendering not run: it needs the graphics renderer)"));
            GetTree().Quit(0);
        }
        catch (Exception ex) { GD.PushError("MCP_ENDPOINT_FAILED " + ex); GetTree().Quit(1); }
    }

    /// <summary>Steps the editor until the work completes. Work that never returns fails its check instead of hanging the run.</summary>
    async Task<T> McpCheckWithin<T>(Task<T> work, string what, double seconds = 30)
    {
        var clock = Stopwatch.StartNew();
        while (!work.IsCompleted)
        {
            if (clock.Elapsed.TotalSeconds > seconds)
                throw new TimeoutException(FormattableString.Invariant($"{what} did not return within {seconds:0} seconds."));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        return await work;
    }

    static async Task<McpCheckAnswer> McpCheckCall(string pipeName, string tool)
    {
        var clock = Stopwatch.StartNew();
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(5000).ConfigureAwait(false);
        await LocalMcpPacket.WriteAsync(pipe, new { method = "tools/call", @params = new { name = tool, arguments = new { } } },
            LocalMcpPacket.RequestLimit, CancellationToken.None).ConfigureAwait(false);
        try
        {
            var packet = await LocalMcpPacket.ReadAsync(pipe, LocalMcpPacket.ResponseLimit, CancellationToken.None).ConfigureAwait(false);
            return packet.TryGetProperty("error", out var error)
                ? new(null, error.GetString(), false, clock.Elapsed.TotalSeconds)
                : new(packet.GetProperty("result"), null, false, clock.Elapsed.TotalSeconds);
        }
        catch (EndOfStreamException) { return new(null, null, true, clock.Elapsed.TotalSeconds); }
    }

    /// <summary>The endpoint itself, with stand-in editor operations: every request gets an answer, and one that
    /// outlasts its time neither closes the pipe silently nor keeps later requests from running.</summary>
    async Task RunMcpOverdueRequestChecks(Action<bool, string> check)
    {
        var release = new TaskCompletionSource<bool>();
        int rendering = 0, stopped = 0, editing = 0;
        async Task<JsonNode> Editor(string method, JsonElement parameters, CancellationToken token)
        {
            string tool = method == "tools/call" ? parameters.GetProperty("name").GetString()! : method;
            switch (tool)
            {
                case "render_until_stopped": // stops when it is told to, as a render waiting for its frame does
                    rendering++;
                    while (!token.IsCancellationRequested) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    stopped++;
                    token.ThrowIfCancellationRequested();
                    break;
                case "edit_that_cannot_stop": // runs to its end whatever the token says, as a long edit or file operation does
                    editing++;
                    await release.Task;
                    break;
                case "refused": throw new InvalidOperationException("The editor refused this request.");
            }
            return new JsonObject { ["tool"] = tool };
        }
        static bool Answered(McpCheckAnswer answer, string tool) =>
            answer.Result is { } result && result.GetProperty("tool").GetString() == tool;

        using var patient = new GoPrevisMcpHost(Editor, TimeSpan.FromSeconds(120));
        using var brisk = new GoPrevisMcpHost(Editor, TimeSpan.FromSeconds(1));
        Action pump = () => { patient.Pump(); brisk.Pump(); };
        async Task Until(Func<bool> reached, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!reached())
            {
                if (clock.Elapsed.TotalSeconds > 30) throw new TimeoutException(what + " did not happen within 30 seconds.");
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
        }
        GetTree().ProcessFrame += pump;
        try
        {
            // Unadvertised: a real MCP helper on this machine must not discover this check as an editor.
            patient.Start(advertise: false);
            brisk.Start(advertise: false);
            Task<McpCheckAnswer> Call(GoPrevisMcpHost host, string tool) => Task.Run(() => McpCheckCall(host.PipeName, tool));

            check(Answered(await McpCheckWithin(Call(patient, "get_scene"), "A plain request"), "get_scene"),
                "a request the editor finishes is answered with its result");
            var refused = await McpCheckWithin(Call(patient, "refused"), "A refused request");
            check(refused.Error == "The editor refused this request.", "an error raised in the editor reaches the client as its message");

            var overdue = await McpCheckWithin(Call(brisk, "render_until_stopped"), "An overdue request");
            check(!overdue.ClosedWithoutAnswer && overdue.Error != null && overdue.Error.Contains("did not finish render_until_stopped within 1 seconds", StringComparison.Ordinal),
                "a request that outlasts its time is answered with an error naming the tool and the time, not with a closed pipe");
            var next = await McpCheckWithin(Call(brisk, "get_scene"), "The request after an overdue one");
            check(stopped == 1 && Answered(next, "get_scene") && next.Seconds < 1,
                "the overdue operation is told to stop and the next request runs straight away");

            var stuck = Call(brisk, "edit_that_cannot_stop");
            await Until(() => editing == 1, "The start of the operation that cannot be stopped");
            var behind = Call(brisk, "get_scene");
            var stuckAnswer = await McpCheckWithin(stuck, "A request that cannot be stopped");
            var behindAnswer = await McpCheckWithin(behind, "A request queued behind it");
            check(stuckAnswer.Error != null && stuckAnswer.Error.Contains("did not finish edit_that_cannot_stop within 1 seconds", StringComparison.Ordinal) &&
                  stuckAnswer.Error.Contains("may still complete", StringComparison.Ordinal),
                "an operation that cannot be stopped is reported as unfinished and possibly still completing");
            check(behindAnswer.Error != null && behindAnswer.Error.Contains("did not start get_scene within 1 seconds", StringComparison.Ordinal) &&
                  behindAnswer.Error.Contains("still working on edit_that_cannot_stop", StringComparison.Ordinal),
                "a request that waited behind it is told which operation held the editor");
            release.TrySetResult(true);
            check(Answered(await McpCheckWithin(Call(brisk, "get_scene"), "A request after the long operation ended"), "get_scene"),
                "requests run again as soon as the long operation returns");

            using (var leaving = new NamedPipeClientStream(".", patient.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await McpCheckWithin(Task.Run(async () =>
                {
                    await leaving.ConnectAsync(5000).ConfigureAwait(false);
                    await LocalMcpPacket.WriteAsync(leaving, new { method = "tools/call", @params = new { name = "render_until_stopped", arguments = new { } } },
                        LocalMcpPacket.RequestLimit, CancellationToken.None).ConfigureAwait(false);
                    return true;
                }), "A client that will hang up");
                await Until(() => rendering == 2, "The start of the operation whose client hangs up");
            }
            await Until(() => stopped == 2, "The stop of the operation whose client hung up");
            var afterHangUp = await McpCheckWithin(Call(patient, "get_scene"), "A request after a client hung up");
            check(stopped == 2 && Answered(afterHangUp, "get_scene"), "a client that hangs up stops its operation and frees the editor for the next request");
        }
        finally
        {
            GetTree().ProcessFrame -= pump;
            release.TrySetResult(true);
        }
    }

    /// <summary>The real tools on the real renderer: a minimized editor draws nothing on its own, and
    /// preview_frame, inspect_view and a shot export still return their pictures.</summary>
    async Task RunMcpMinimizedWindowChecks(Action<bool, string> check)
    {
        async Task Step(int frames) { for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task<Image> Picture(string tool, JsonObject arguments)
        {
            using var call = JsonDocument.Parse(new JsonObject { ["name"] = tool, ["arguments"] = arguments }.ToJsonString());
            var result = await McpCheckWithin(HandleMcpRequest("tools/call", call.RootElement, CancellationToken.None), tool);
            var content = result["content"]!.AsArray();
            if (result["isError"] != null) throw new InvalidOperationException(tool + " failed: " + content[0]!["text"]!.GetValue<string>());
            var image = new Image();
            var png = Convert.FromBase64String(content.First(part => part!["type"]!.GetValue<string>() == "image")!["data"]!.GetValue<string>());
            if (image.LoadPngFromBuffer(png) != Godot.Error.Ok) throw new InvalidDataException(tool + " did not return a PNG.");
            image.Convert(Image.Format.Rgb8);
            return image;
        }
        static int Contrast(Image image) { var bytes = image.GetData(); return bytes.Max() - bytes.Min(); }
        static int Difference(Image a, Image b)
        {
            if (a.GetSize() != b.GetSize()) return 255;
            byte[] first = a.GetData(), second = b.GetData();
            int worst = 0;
            for (int i = 0; i < first.Length; i++) worst = Math.Max(worst, Math.Abs(first[i] - second[i]));
            return worst;
        }

        await Step(4);
        var window = GetWindow();
        var shownMode = window.Mode;
        double time = _time, later = Math.Min(_duration, _time + 1.5);
        string revision = McpDocumentRevision();
        string folder = Path.Combine(ProjectSettings.GlobalizePath("res://output/mcp-endpoint-checks"), "run-" + Guid.NewGuid().ToString("N")[..10]);
        JsonObject Shot(double at) => new() { ["width"] = 320, ["time"] = at };
        JsonObject Plan() => new() { ["mode"] = "top", ["width"] = 320 };

        using var shownShot = await Picture("preview_frame", Shot(time));
        using var shownLater = await Picture("preview_frame", Shot(later));
        using var shownPlan = await Picture("inspect_view", Plan());
        check(Contrast(shownShot) >= 24 && Contrast(shownPlan) >= 24 && Difference(shownShot, shownLater) > 8,
            "the starter scene gives a camera frame, a later frame that differs and a plan view to compare against");

        window.Mode = Window.ModeEnum.Minimized;
        try
        {
            for (int i = 0; i < 120 && DisplayServer.WindowCanDraw(); i++) await Step(1);
            int drawn = Engine.GetFramesDrawn();
            await Step(8);
            check(!DisplayServer.WindowCanDraw() && Engine.GetFramesDrawn() == drawn,
                "a minimized editor keeps stepping but draws no frame on its own");

            using var hiddenShot = await Picture("preview_frame", Shot(time));
            check(Difference(shownShot, hiddenShot) <= 2, "preview_frame returns the same picture while the editor is minimized");
            using var hiddenPlan = await Picture("inspect_view", Plan());
            check(Difference(shownPlan, hiddenPlan) <= 2, "inspect_view returns the same picture while the editor is minimized");
            using var hiddenLater = await Picture("preview_frame", Shot(later));
            check(Difference(shownLater, hiddenLater) <= 2 && _time == time && McpDocumentRevision() == revision,
                "a minimized preview of another time shows that time, then restores the playhead and leaves the revision alone");

            var export = await McpCheckWithin(ExportShotAsync(new ShotExportSettings { OutputDirectory = folder, Width = 320, Height = 180, Fps = 24,
                StartSeconds = time, EndSeconds = time + 2 / 24.0, ExportMp4 = false, ExportPngSequence = true,
                IncludeColor = true, IncludeDepth = false, IncludePose = false }), "A minimized shot export", 120);
            var frames = Directory.GetFiles(Path.Combine(folder, "color"), "*.png").OrderBy(path => path, StringComparer.Ordinal).ToArray();
            using var exported = frames.Length > 0 ? Image.LoadFromFile(frames[0]) : Image.CreateEmpty(1, 1, false, Image.Format.Rgb8);
            exported.Convert(Image.Format.Rgb8);
            check(export.FrameCount == 2 && frames.Length == 2 && Contrast(exported) >= 24 && _time == time,
                "a shot export writes its rendered frames while the editor is minimized");
            check(!DisplayServer.WindowCanDraw(), "none of this restores the window");
        }
        finally
        {
            window.Mode = shownMode;
            await Step(4);
        }
        using var restored = await Picture("preview_frame", Shot(time));
        check(DisplayServer.WindowCanDraw() && Difference(shownShot, restored) <= 2, "the restored editor draws again and previews as before");
    }

    /// <summary>Verifies the embedded Streamable HTTP MCP endpoint (/mcp + /health), session lifecycle, security guards and fallback port.</summary>
    async Task RunMcpHttpEndpointChecks(Action<bool, string> check)
    {
        using var host = new GoPrevisMcpHost(HandleMcpRequest);
        Action pump = () => host.Pump();
        GetTree().ProcessFrame += pump;
        string appDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? AppContext.BaseDirectory;
        var server = new GoPrevisMcpHttpServer(host, AppVersion, appDir, portStart: 0, portEnd: 0);
        int boundPort = 0;
        try
        {
            host.Start(advertise: false);
            server.Start();
            boundPort = server.Port;
            check(boundPort > 0 && server.EndpointUrl == $"http://127.0.0.1:{boundPort}/mcp",
                "Streamable HTTP MCP server binds a loopback port and exposes /mcp");

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };

            // 1. GET /health
            var healthResp = await McpCheckWithin(http.GetAsync(server.HealthUrl), "HTTP GET /health");
            string healthBody = await McpCheckWithin(healthResp.Content.ReadAsStringAsync(), "HTTP /health body");
            using (var healthDoc = JsonDocument.Parse(healthBody))
            {
                var root = healthDoc.RootElement;
                check(healthResp.StatusCode == HttpStatusCode.OK
                    && root.GetProperty("ok").GetBoolean()
                    && root.GetProperty("service").GetString() == "goprevis-mcp"
                    && root.GetProperty("version").GetString() == AppVersion
                    && root.GetProperty("port").GetInt32() == boundPort
                    && root.GetProperty("mcpUrl").GetString() == server.EndpointUrl,
                    "GET /health returns 200 with service metadata and active /mcp URL");
            }

            async Task<(HttpResponseMessage Response, string Body)> PostMcp(string json, string? sessionId = null, string? origin = null, bool chunked = false)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, server.EndpointUrl);
                req.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
                if (sessionId != null) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);
                if (origin != null) req.Headers.TryAddWithoutValidation("Origin", origin);
                if (chunked)
                {
                    req.Headers.TransferEncodingChunked = true;
                    req.Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(json)));
                    req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                }
                else
                {
                    req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                }
                var resp = await McpCheckWithin(http.SendAsync(req), "HTTP POST /mcp");
                string body = await McpCheckWithin(resp.Content.ReadAsStringAsync(), "HTTP POST /mcp body");
                return (resp, body);
            }

            // 2. initialize
            var (initResp, initBody) = await PostMcp(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"http-check","version":"1"}}}""");
            string? sid = initResp.Headers.TryGetValues("Mcp-Session-Id", out var sidVals) ? sidVals.FirstOrDefault() : null;
            using (var initDoc = JsonDocument.Parse(initBody))
            {
                var result = initDoc.RootElement.GetProperty("result");
                check(initResp.StatusCode == HttpStatusCode.OK
                    && !string.IsNullOrWhiteSpace(sid)
                    && result.GetProperty("protocolVersion").GetString() == "2025-11-25"
                    && result.GetProperty("serverInfo").GetProperty("name").GetString() == "goprevis"
                    && result.GetProperty("serverInfo").GetProperty("version").GetString() == AppVersion
                    && result.GetProperty("instructions").GetString()!.Contains("get_program_guide", StringComparison.Ordinal),
                    "POST /mcp initialize returns 200, Mcp-Session-Id header, serverInfo and instructions");
            }
            initResp.Dispose();

            // 3. notifications/initialized -> 202 Accepted
            var (notifResp, notifBody) = await PostMcp("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", sid);
            check(notifResp.StatusCode == HttpStatusCode.Accepted && notifBody.Length == 0,
                "POST /mcp notifications/initialized returns 202 Accepted with empty body");
            notifResp.Dispose();

            // 4. tools/list -> all 30 tools (26 live + 4 knowledge/python)
            var (toolsResp, toolsBody) = await PostMcp("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""", sid);
            using (var toolsDoc = JsonDocument.Parse(toolsBody))
            {
                var names = toolsDoc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                    .Select(t => t.GetProperty("name").GetString()!).ToHashSet(StringComparer.Ordinal);
                check(toolsResp.StatusCode == HttpStatusCode.OK
                    && names.Count == 30
                    && names.Contains("get_scene")
                    && names.Contains("apply_edits")
                    && names.Contains("render_batch")
                    && names.Contains("get_program_guide")
                    && names.Contains("search_program_help")
                    && names.Contains("read_program_help")
                    && names.Contains("get_python_environment"),
                    "POST /mcp tools/list returns all 29 live and knowledge tools");
            }
            toolsResp.Dispose();

            // 5. resources/list & resources/read
            var (resListResp, resListBody) = await PostMcp("""{"jsonrpc":"2.0","id":3,"method":"resources/list","params":{}}""", sid);
            int resourceCount = 0;
            using (var resDoc = JsonDocument.Parse(resListBody))
            {
                resourceCount = resDoc.RootElement.GetProperty("result").GetProperty("resources").GetArrayLength();
                check(resListResp.StatusCode == HttpStatusCode.OK && resourceCount >= 30,
                    "POST /mcp resources/list exposes embedded GoPrevis help resources");
            }
            resListResp.Dispose();

            var (resReadResp, resReadBody) = await PostMcp(
                """{"jsonrpc":"2.0","id":4,"method":"resources/read","params":{"uri":"goprevis://help/agent/recipes"}}""", sid);
            using (var readDoc = JsonDocument.Parse(resReadBody))
            {
                var item = readDoc.RootElement.GetProperty("result").GetProperty("contents")[0];
                check(resReadResp.StatusCode == HttpStatusCode.OK
                    && item.GetProperty("mimeType").GetString() == "text/markdown"
                    && item.GetProperty("text").GetString()!.Length > 200,
                    "POST /mcp resources/read returns embedded markdown content");
            }
            resReadResp.Dispose();

            // 6. get_program_guide & get_python_environment
            var (guideResp, guideBody) = await PostMcp(
                """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"get_program_guide","arguments":{}}}""", sid);
            using (var guideDoc = JsonDocument.Parse(guideBody))
            {
                var contentText = guideDoc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using var inner = JsonDocument.Parse(contentText);
                check(guideResp.StatusCode == HttpStatusCode.OK
                    && inner.RootElement.GetProperty("topics").GetArrayLength() == resourceCount
                    && inner.RootElement.GetProperty("liveTools").GetArrayLength() == 26,
                    "POST /mcp tools/call get_program_guide returns topic index and live tool list");
            }
            guideResp.Dispose();

            var (pyResp, pyBody) = await PostMcp(
                """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"get_python_environment","arguments":{}}}""", sid);
            using (var pyDoc = JsonDocument.Parse(pyBody))
            {
                var contentText = pyDoc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using var inner = JsonDocument.Parse(contentText);
                check(pyResp.StatusCode == HttpStatusCode.OK && !string.IsNullOrWhiteSpace(inner.RootElement.GetProperty("status").GetString()),
                    "POST /mcp tools/call get_python_environment responds with environment status");
            }
            pyResp.Dispose();

            // 7. Live editor tool: get_scene (dispatched onto Godot main thread via host.Pump)
            var (sceneResp, sceneBody) = await PostMcp(
                """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"get_scene","arguments":{}}}""", sid);
            using (var sceneDoc = JsonDocument.Parse(sceneBody))
            {
                var text = sceneDoc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
                using var scene = JsonDocument.Parse(text);
                check(sceneResp.StatusCode == HttpStatusCode.OK
                    && scene.RootElement.GetProperty("version").GetString() == AppVersion
                    && scene.RootElement.GetProperty("cameras").GetArrayLength() >= 1
                    && !string.IsNullOrWhiteSpace(scene.RootElement.GetProperty("revision").GetString()),
                    "POST /mcp tools/call get_scene runs live on Godot main thread and returns scene state");
            }
            sceneResp.Dispose();

            // 8. Chunked transfer encoding + JSON-RPC batch + loopback Origin
            var (batchResp, batchBody) = await PostMcp(
                """[{"jsonrpc":"2.0","id":"b1","method":"ping","params":{}},{"jsonrpc":"2.0","id":"b2","method":"ping","params":{}}]""",
                sid, origin: "http://127.0.0.1:3000", chunked: true);
            using (var batchDoc = JsonDocument.Parse(batchBody))
            {
                string? acao = batchResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var v) ? v.FirstOrDefault() : null;
                check(batchResp.StatusCode == HttpStatusCode.OK
                    && batchDoc.RootElement.ValueKind == JsonValueKind.Array
                    && batchDoc.RootElement.GetArrayLength() == 2
                    && acao == "http://127.0.0.1:3000",
                    "POST /mcp handles Transfer-Encoding: chunked, JSON-RPC batches and loopback Origin");
            }
            batchResp.Dispose();

            // 9. GET /mcp -> 405, OPTIONS /mcp -> 204
            var getResp = await McpCheckWithin(http.GetAsync(server.EndpointUrl), "HTTP GET /mcp");
            check(getResp.StatusCode == HttpStatusCode.MethodNotAllowed, "GET /mcp returns 405 Method Not Allowed");
            getResp.Dispose();

            using (var optReq = new HttpRequestMessage(HttpMethod.Options, server.EndpointUrl))
            {
                var optResp = await McpCheckWithin(http.SendAsync(optReq), "HTTP OPTIONS /mcp");
                check(optResp.StatusCode == HttpStatusCode.NoContent, "OPTIONS /mcp returns 204 No Content");
                optResp.Dispose();
            }

            // 10. Unknown session -> 404
            var (staleResp, _) = await PostMcp("""{"jsonrpc":"2.0","id":8,"method":"ping","params":{}}""", "nonexistent-session-id");
            check(staleResp.StatusCode == HttpStatusCode.NotFound, "POST /mcp with unknown Mcp-Session-Id returns 404");
            staleResp.Dispose();

            // 11. Foreign Origin -> 403
            var (originResp, _) = await PostMcp("""{"jsonrpc":"2.0","id":9,"method":"ping","params":{}}""", sid, origin: "https://evil.example");
            check(originResp.StatusCode == HttpStatusCode.Forbidden, "POST /mcp rejects foreign Origin with 403 Forbidden");
            originResp.Dispose();

            // 12. Spoofed Host header (DNS rebinding guard) -> 403
            string rawStatus = await McpCheckWithin(Task.Run(async () =>
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, boundPort).ConfigureAwait(false);
                using var stream = tcp.GetStream();
                byte[] reqBytes = Encoding.ASCII.GetBytes("GET /health HTTP/1.1\r\nHost: evil.example\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(reqBytes).ConfigureAwait(false);
                using var reader = new StreamReader(stream, Encoding.ASCII);
                return await reader.ReadLineAsync().ConfigureAwait(false) ?? "";
            }), "Spoofed Host check");
            check(rawStatus.Contains("403", StringComparison.Ordinal), "Spoofed Host header is rejected with 403 Forbidden");

            // 13. DELETE /mcp invalidates session -> subsequent POST returns 404
            using (var delReq = new HttpRequestMessage(HttpMethod.Delete, server.EndpointUrl))
            {
                delReq.Headers.TryAddWithoutValidation("Mcp-Session-Id", sid!);
                var delResp = await McpCheckWithin(http.SendAsync(delReq), "HTTP DELETE /mcp");
                check(delResp.StatusCode == HttpStatusCode.NoContent, "DELETE /mcp returns 204 No Content");
                delResp.Dispose();
            }
            var (afterDelResp, _) = await PostMcp("""{"jsonrpc":"2.0","id":10,"method":"ping","params":{}}""", sid);
            check(afterDelResp.StatusCode == HttpStatusCode.NotFound, "Using a deleted Mcp-Session-Id returns 404");
            afterDelResp.Dispose();

            // 14. Port fallback when preferred port is already occupied
            using (var blocker = new TcpListener(IPAddress.Loopback, 0))
            {
                blocker.Start();
                int busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;
                using var fallback = new GoPrevisMcpHttpServer(host, AppVersion, appDir, busyPort, busyPort + 10);
                fallback.Start();
                var fbResp = await McpCheckWithin(http.GetAsync(fallback.HealthUrl), "Fallback HTTP /health");
                check(fallback.Port > busyPort && fbResp.StatusCode == HttpStatusCode.OK,
                    "Streamable HTTP MCP falls back to the next free port when the first port is occupied");
                fbResp.Dispose();
            }
        }
        finally
        {
            server.Dispose();
            GetTree().ProcessFrame -= pump;
        }

        // 15. Disposing HTTP server closes port immediately
        bool closed = await McpCheckWithin(Task.Run(async () =>
        {
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, boundPort).ConfigureAwait(false);
                return false;
            }
            catch (SocketException) { return true; }
        }), "HTTP server close check");
        check(closed, "Disposing Streamable HTTP MCP server closes its TCP port immediately");
    }
}
