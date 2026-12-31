using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public enum MarvinState { NotRunning, Off, Loading, Ready, Failed }

/// <summary>The model Marvin runs. Each thinking level carries the request fields that select it, deepest first.</summary>
public sealed record MarvinModel(string Name, string Url, int Context, bool Vision, IReadOnlyList<KeyValuePair<string, JsonObject>> Thinking)
{
    /// <summary>The request fields for a length of thinking, from the levels this model has.</summary>
    public JsonObject ThinkingFields(string length)
    {
        var levels = Thinking.Where(level => level.Key != "off").ToList();
        if (levels.Count == 0) levels = Thinking.ToList();
        if (levels.Count == 0) return new JsonObject();
        JsonObject? Level(string name) => levels.FirstOrDefault(level => level.Key == name).Value;
        var chosen = length switch
        {
            MarvinConnection.Quick => levels[^1].Value,
            MarvinConnection.Maximum => levels[0].Value,
            _ => Level("high") ?? Level("medium") ?? levels[0].Value
        };
        return chosen.DeepClone().AsObject();
    }
}

public sealed record MarvinStatus(MarvinState State, string Error = "", bool Busy = false, MarvinModel? Model = null);

/// <summary>Finds Marvin, the local model program, and tells what it runs. GoPrevis keeps its own tools and review; Marvin only answers.</summary>
public sealed class MarvinConnection : IDisposable
{
    public const string Quick = "quick", Thorough = "thorough", Maximum = "maximum";
    public const string DefaultAddress = "http://127.0.0.1:7860";
    public const string NotRunningText = "Marvin is not running. Start it on this computer and try again.";

    readonly HttpClient _http;
    public MarvinConnection(HttpMessageHandler? handler = null) =>
        _http = new HttpClient(handler ?? new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
    public void Dispose() => _http.Dispose();

    /// <summary>The address as typed, completed to a URL; empty stands for the usual one.</summary>
    public static string Address(string typed)
    {
        typed = typed.Trim().TrimEnd('/');
        if (typed == "") return "";
        if (!typed.Contains("://")) typed = "http://" + typed;
        if (!Uri.TryCreate(typed, UriKind.Absolute, out var url)) throw new ArgumentException("Enter Marvin's address like " + DefaultAddress + ".");
        return url.GetLeftPart(UriPartial.Authority);
    }

    public async Task<MarvinStatus> ReadAsync(string address, CancellationToken cancellation) => (await FindAsync(address, cancellation)).Status;

    async Task<(string Url, MarvinStatus Status)> FindAsync(string address, CancellationToken cancellation)
    {
        address = Address(address);
        // Marvin takes the next free port when another program holds its usual one.
        string[] places = address != "" ? new[] { address } : Enumerable.Range(7860, 5).Select(port => "http://127.0.0.1:" + port).ToArray();
        var answers = await Task.WhenAll(places.Select(place => AskAsync(place, cancellation)));
        for (int i = 0; i < places.Length; i++) if (answers[i] is { } status) return (places[i], status);
        return (places[0], new MarvinStatus(MarvinState.NotRunning));
    }

    async Task<MarvinStatus?> AskAsync(string place, CancellationToken cancellation)
    {
        try
        {
            var (code, body) = await GetAsync(place + "/api/assistant", cancellation);
            if (code == HttpStatusCode.OK && Text(body?["schema"]).StartsWith("marvin.assistant/", StringComparison.Ordinal)) return Describe(body!);
            // Marvin 1.29 and older has no description of its model for other programs.
            (code, body) = await GetAsync(place + "/api/runtime", cancellation);
            return code == HttpStatusCode.OK && body?["switch"] is JsonObject ? await DescribeOlderAsync(place, body, cancellation) : null;
        }
        catch (Exception error) when (error is HttpRequestException or IOException || error is OperationCanceledException && !cancellation.IsCancellationRequested)
        { return null; }
    }

    async Task<(HttpStatusCode Code, JsonObject? Body)> GetAsync(string url, CancellationToken cancellation)
    {
        using var response = await _http.GetAsync(url, cancellation);
        string text = await response.Content.ReadAsStringAsync(cancellation);
        try { return (response.StatusCode, JsonNode.Parse(text) as JsonObject); }
        catch (JsonException) { return (response.StatusCode, null); }
    }

    static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : "";
    static bool Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;
    static int Number(JsonNode? node) => node is JsonValue value && value.TryGetValue(out int number) ? number : 0;

    static MarvinStatus Describe(JsonObject body)
    {
        MarvinModel? model = null;
        if (body["model"] is JsonObject found)
            model = new MarvinModel(Text(found["name"]), Text(body["base_url"]).TrimEnd('/'), Number(found["context"]), Flag(found["vision"]),
                (found["thinking"] as JsonObject ?? new JsonObject()).Where(level => level.Value is JsonObject)
                    .Select(level => KeyValuePair.Create(level.Key, level.Value!.DeepClone().AsObject())).ToArray());
        var state = Text(body["status"]) switch
        {
            "ready" => model == null ? MarvinState.Off : MarvinState.Ready,
            "loading" => MarvinState.Loading,
            "failed" => MarvinState.Failed,
            _ => MarvinState.Off
        };
        return new MarvinStatus(state, Text(body["error"]), Flag(body["busy"]), model);
    }

    async Task<MarvinStatus> DescribeOlderAsync(string place, JsonObject body, CancellationToken cancellation)
    {
        string status = Text(body["status"]), error = Text(body["switch"]!["error"]);
        if (Text(body["switch"]!["status"]) == "starting" || status == "starting") return new MarvinStatus(MarvinState.Loading);
        if (status != "running") return new MarvinStatus(error == "" ? MarvinState.Off : MarvinState.Failed, error);
        string url = new UriBuilder(place) { Port = 8080, Path = "/v1" }.Uri.ToString();
        var (_, list) = await GetAsync(url + "/models", cancellation);
        int context = Number(list?["data"]?[0]?["meta"]?["n_ctx"]);
        // Every model knows the low level; its longest thinking is what it does unasked.
        var low = new JsonObject { ["reasoning_effort"] = "low", ["chat_template_kwargs"] = new JsonObject { ["reasoning_effort"] = "low" } };
        return new MarvinStatus(MarvinState.Ready, Model: new MarvinModel("", url, context, true,
            new[] { KeyValuePair.Create("high", new JsonObject()), KeyValuePair.Create("low", low) }));
    }

    /// <summary>Wait until Marvin's model answers; a Marvin without a loaded model is asked to load its last one.</summary>
    public async Task<MarvinModel> ReadyAsync(string address, Action<string> progress, CancellationToken cancellation, int pollMilliseconds = 1000)
    {
        bool asked = false; int idle = 0;
        while (true)
        {
            var (url, status) = await FindAsync(address, cancellation);
            switch (status.State)
            {
                case MarvinState.Ready:
                    if (status.Busy) progress("Marvin is working on something else · your shot follows it…");
                    return status.Model!;
                case MarvinState.NotRunning: throw new InvalidOperationException(NotRunningText);
                case MarvinState.Loading: asked = true; idle = 0; progress("Marvin is loading the model…"); break;
                default:
                    if (!asked)
                    {
                        asked = true; progress("Asking Marvin to load the model…");
                        try { using var response = await _http.PostAsync(url + "/api/runtime/autostart", null, cancellation); }
                        catch (HttpRequestException) { throw new InvalidOperationException(NotRunningText); }
                    }
                    else if (status.State == MarvinState.Failed) throw new InvalidOperationException("Marvin could not load the model: " + status.Error);
                    else if (++idle >= 15) throw new InvalidOperationException("Marvin did not load a model. Load one in Marvin's settings and try again.");
                    break;
            }
            await Task.Delay(pollMilliseconds, cancellation);
        }
    }

    /// <summary>One line about the connection for the AI Director window.</summary>
    public static string Line(MarvinStatus? status) => status switch
    {
        null => "Looking for Marvin…",
        { State: MarvinState.Ready, Model: { } model } => "Marvin" + (model.Name == "" ? "" : " · " + model.Name) +
            (status.Busy ? " · working on something else, your shot will follow" : " · ready on this computer, no cost"),
        { State: MarvinState.Loading } => "Marvin is loading the model…",
        { State: MarvinState.Off } => "Marvin has no model loaded · Build shot loads its last one",
        { State: MarvinState.Failed } => "Marvin could not load the model: " + status.Error,
        _ => "Marvin is not running · start it on this computer"
    };
}
