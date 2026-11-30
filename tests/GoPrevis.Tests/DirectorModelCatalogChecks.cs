using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis.Tests;

internal static class DirectorModelCatalogChecks
{
    private sealed class DirectoryHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    internal static async Task Run(Action<bool, string> check)
    {
        string directory = Directory.CreateTempSubdirectory("goprevis-models-").FullName;
        string cache = Path.Combine(directory, "directory.json");
        try
        {
            var bundled = DirectorModelCatalog.Load(cache);
            check(bundled.IsBundled && !bundled.IsFresh && bundled.Models.Count > 10, "First launch has a searchable compatible model directory offline.");
            check(DirectorModelCatalog.Search(bundled.Models, "Astra 6.2").Any(m => m.Id == "openai/gpt-6.2-astra"),
                "Search finds a model from words in a different order.");
            check(DirectorModelCatalog.Search(bundled.Models, "google/gemini-4-neon")[0].Id == "google/gemini-4-neon",
                "Search places an exact model ID first.");

            const string model = """
              {"id":"vendor/vision-a","name":"Vendor: Vision A","architecture":{"input_modalities":["text","image"],"output_modalities":["text"]},"supported_parameters":["tools","reasoning","max_tokens"],"endpoints":["/api/v1/chat/completions"],"pricing":{"prompt":"1.75e-7","completion":0},"context_length":123456,"top_provider":{"max_completion_tokens":12345}}
              """;
            string longestId = "vendor/" + new string('a', DirectorModelCatalog.MaxModelIdLength - "vendor/".Length);
            var atLimit = JsonNode.Parse(model)!.AsObject(); atLimit["id"] = longestId;
            var tooLong = atLimit.DeepClone().AsObject(); tooLong["id"] = longestId + "a";
            var limitRows = new JsonObject { ["data"] = new JsonArray(tooLong, atLimit) };
            var settings = new AiConnectionSettings();
            settings.SelectCustom(DirectorModelCatalog.Parse(limitRows.ToJsonString()).Single().Id);
            string oldProfile = Path.Combine(directory, "previous-profile.json");
            File.WriteAllText(oldProfile, new JsonObject {["ProfileId"] = longestId}.ToJsonString());
            check(settings.Model == longestId && DirectorModelCatalog.IsValidModelId(longestId) &&
                AiConnectionSettings.Load(oldProfile).Model == longestId && !DirectorModelCatalog.IsValidModelId(longestId + "a"),
                "The browser, settings migration, selection and request validator share the full 200-character model-ID limit.");
            var rows = new JsonArray(JsonNode.Parse(model));
            void Variant(string id, Action<JsonObject> edit)
            {
                var row = JsonNode.Parse(model)!.AsObject();
                row["id"] = id; edit(row); rows.Add(row);
            }
            Variant("vendor/no-tools", r => r["supported_parameters"] = new JsonArray("temperature"));
            Variant("vendor/text-only", r => r["architecture"]!["input_modalities"] = new JsonArray("text"));
            Variant("vendor/no-text-output", r => r["architecture"]!["output_modalities"] = new JsonArray("image"));
            Variant("vendor/vision-a:batch", _ => {});
            Variant("vendor/not-chat", r => r["endpoints"] = new JsonArray("/api/v1/images"));
            Variant("vendor/expired", r => r["expiration_date"] = "2000-01-01");
            Variant("vendor/vision-a", _ => {});
            string json = new JsonObject {["data"] = rows}.ToJsonString();

            using var success = new HttpClient(new DirectoryHandler(request => {
                check(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == DirectorModelCatalog.DirectoryUrl &&
                    request.Headers.Authorization == null, "Refresh sends an anonymous GET to the provider catalogue.");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }));
            var live = await DirectorModelCatalog.RefreshAsync(cache, client: success);
            check(live.Source == DirectorCatalogSource.Live && live.IsFresh && live.Models.Count == 1,
                "Model filtering requires tools, vision and text output, removes batch, expired and non-chat variants, and deduplicates IDs.");
            var item = live.Models.Single();
            check(item.InputPerMillionUsd == .175m && item.OutputPerMillionUsd == 0 && item.ContextLength == 123456 &&
                item.MaxCompletionTokens == 12345 && item.SupportsReasoning && item.SupportsMaxTokens && !item.SupportsMaxCompletionTokens &&
                !item.SupportsStructuredOutputs, "Prices, provider token limits and optional capabilities survive parsing.");
            check(DirectorModelCatalog.Find("vendor/vision-a") != null && DirectorModelCatalog.Find("openai/gpt-6.2-sol") == null,
                "A successful refresh replaces the old directory, including removed models.");

            byte[] saved = File.ReadAllBytes(cache);
            using var invalid = new HttpClient(new DirectoryHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent("""{"data":[]}""", Encoding.UTF8, "application/json")
            }));
            bool rejected = false;
            try { await DirectorModelCatalog.RefreshAsync(cache, client: invalid); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected && File.ReadAllBytes(cache).SequenceEqual(saved) && DirectorModelCatalog.Find(item.Id) == item,
                "An unusable provider response leaves the valid directory and disk cache intact.");

            string secondPath = Path.Combine(directory, "reloaded.json");
            File.WriteAllBytes(secondPath, saved);
            var restored = DirectorModelCatalog.Load(secondPath);
            check(restored.Source == DirectorCatalogSource.Cached && restored.Models.Single() == item && restored.FetchedAtUtc == live.FetchedAtUtc,
                "The directory reloads from disk offline with its original fetch time.");
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            rejected = false;
            try { await DirectorModelCatalog.RefreshAsync(cache, success, cancelled.Token); }
            catch (OperationCanceledException) { rejected = true; }
            check(rejected && File.ReadAllBytes(cache).SequenceEqual(saved), "Cancelling a refresh preserves the saved catalogue.");
            File.WriteAllText(secondPath, "partial");
            check(DirectorModelCatalog.Load(secondPath).IsBundled, "A damaged cache recovers with the bundled directory.");
        }
        finally { Directory.Delete(directory, true); }
    }
}
