using Godot;
using GoPrevis.Mcp;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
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
}
