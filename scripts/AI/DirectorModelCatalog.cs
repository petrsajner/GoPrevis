using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

/// <summary>Prices are OpenRouter's listed USD rates per million text tokens.</summary>
public sealed record DirectorCatalogModel(string Id, string Name, decimal? InputPerMillionUsd,
    decimal? OutputPerMillionUsd, int? ContextLength, int? MaxCompletionTokens, bool SupportsReasoning,
    bool SupportsMaxTokens = true, bool SupportsMaxCompletionTokens = false, DateOnly? ExpiresOn = null,
    bool SupportsStructuredOutputs = false)
{
    [JsonIgnore]
    public string PriceLabel => InputPerMillionUsd == null && OutputPerMillionUsd == null
        ? "Token pricing unavailable"
        : $"{FormatPrice(InputPerMillionUsd)} input / {FormatPrice(OutputPerMillionUsd)} output per 1M tokens";

    private static string FormatPrice(decimal? price) =>
        price.HasValue ? "$" + price.Value.ToString("0.00####", CultureInfo.InvariantCulture) : "Unknown";
}

public enum DirectorCatalogSource { Bundled, Cached, Live }

public sealed record DirectorCatalogSnapshot(IReadOnlyList<DirectorCatalogModel> Models,
    DateTimeOffset? FetchedAtUtc, DirectorCatalogSource Source)
{
    public bool IsBundled => Source == DirectorCatalogSource.Bundled;
    public bool IsFresh => !IsBundled && FetchedAtUtc.HasValue &&
        DateTimeOffset.UtcNow - FetchedAtUtc.Value < TimeSpan.FromDays(1);
}

/// <summary>Anonymous directory of models usable for image review and tool calls on the chat endpoint.</summary>
public static class DirectorModelCatalog
{
    public const string DirectoryUrl = "https://openrouter.ai/api/v1/models";
    public const int MaxModelIdLength = 200;
    public static bool IsValidModelId(string? id) => id is { Length: > 0 and <= MaxModelIdLength } &&
        !id.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
    private const string BundledResource = "GoPrevis.AI.DirectorModelCatalogSnapshot.json";
    private const int MaxBytes = 8 * 1024 * 1024;
    private const int FormatVersion = 1;
    private sealed record StoredCatalog(int Version, DateTimeOffset FetchedAtUtc, List<DirectorCatalogModel> Models);
    private sealed record State(string Path, DirectorCatalogSnapshot Snapshot);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient PublicClient = new();
    private static readonly Lazy<DirectorCatalogSnapshot> Defaults = new(ReadBundled);
    private static State? _latest;
    public static IReadOnlyList<DirectorCatalogModel> Bundled => Defaults.Value.Models;

    private static DirectorCatalogSnapshot ReadBundled()
    {
        using var stream = typeof(DirectorModelCatalog).Assembly.GetManifestResourceStream(BundledResource)
            ?? throw new InvalidDataException("Bundled model directory is missing.");
        return ReadStored(stream, DirectorCatalogSource.Bundled);
    }

    public static DirectorCatalogModel? Find(string id)
    {
        var snapshot = Volatile.Read(ref _latest)?.Snapshot ?? Defaults.Value;
        return snapshot.Models.FirstOrDefault(item => item.Id.Equals(id, StringComparison.Ordinal));
    }

    public static DirectorCatalogSnapshot Load(string cachePath)
    {
        var latest = Volatile.Read(ref _latest);
        if (latest?.Path == cachePath && latest.Snapshot.Source == DirectorCatalogSource.Live &&
            latest.Snapshot.IsFresh) return latest.Snapshot;

        DirectorCatalogSnapshot snapshot;
        try
        {
            using var file = File.OpenRead(cachePath);
            snapshot = ReadStored(file, DirectorCatalogSource.Cached);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            snapshot = Defaults.Value;
        }
        Volatile.Write(ref _latest, new State(cachePath, snapshot));
        return snapshot;
    }

    private static DirectorCatalogSnapshot ReadStored(Stream stream, DirectorCatalogSource source)
    {
        if (stream.Length > MaxBytes) throw new InvalidDataException("The model directory is too large.");
        var stored = JsonSerializer.Deserialize<StoredCatalog>(stream, Json);
        if (stored?.Version != FormatVersion || stored.Models == null || stored.FetchedAtUtc == default ||
            (source == DirectorCatalogSource.Cached && stored.FetchedAtUtc > DateTimeOffset.UtcNow.AddMinutes(5)))
            throw new InvalidDataException("Unsupported or invalid model directory.");
        var models = ValidateAndSort(stored.Models);
        return new(models, stored.FetchedAtUtc, source);
    }

    public static Task<DirectorCatalogSnapshot> RefreshAsync(string cachePath, CancellationToken ct = default) =>
        RefreshAsync(cachePath, PublicClient, ct);

    public static async Task<DirectorCatalogSnapshot> RefreshAsync(string cachePath, HttpClient client,
        CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, DirectoryUrl);
            using var response = await client.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxBytes)
                throw new InvalidDataException("The model directory is too large.");
            using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var data = new MemoryStream();
            byte[] buffer = new byte[65536];
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (data.Length + read > MaxBytes) throw new InvalidDataException("The model directory is too large.");
                data.Write(buffer, 0, read);
            }
            using var document = JsonDocument.Parse(data.GetBuffer().AsMemory(0, checked((int)data.Length)));
            var models = Parse(document.RootElement);
            var now = DateTimeOffset.UtcNow;
            var snapshot = new DirectorCatalogSnapshot(models, now, DirectorCatalogSource.Live);
            ct.ThrowIfCancellationRequested();
            SaveCache(cachePath, new StoredCatalog(FormatVersion, now, models.ToList()));
            Volatile.Write(ref _latest, new State(cachePath, snapshot));
            return snapshot;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("OpenRouter did not return its model directory in time.", ex);
        }
    }

    private static void SaveCache(string cachePath, StoredCatalog stored)
    {
        string temporary = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(cachePath))!);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(file, stored, Json);
            File.Move(temporary, cachePath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only profile can still use the fresh in-memory directory.
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static IReadOnlyList<DirectorCatalogModel> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Parse(document.RootElement);
    }

    private static IReadOnlyList<DirectorCatalogModel> Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("OpenRouter returned an invalid model directory.");
        var models = new List<DirectorCatalogModel>();
        foreach (var row in data.EnumerateArray())
        {
            string? id = Text(row, "id"), name = Text(row, "name");
            var architecture = Property(row, "architecture");
            var parameters = Property(row, "supported_parameters");
            var endpoints = Property(row, "endpoints");
            if (id == null || name == null || !Has(parameters, "tools") ||
                !Has(Property(architecture, "input_modalities"), "image") ||
                !Has(Property(architecture, "input_modalities"), "text") ||
                !Has(Property(architecture, "output_modalities"), "text") ||
                (endpoints.ValueKind == JsonValueKind.Array && !Has(endpoints, "/api/v1/chat/completions")))
                continue;
            var price = Property(row, "pricing");
            var provider = Property(row, "top_provider");
            DateOnly? expires = DateOnly.TryParse(Text(row, "expiration_date"), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var end) ? end : null;
            models.Add(new(id, name, PerMillion(price, "prompt"), PerMillion(price, "completion"),
                PositiveInt(row, "context_length") ?? PositiveInt(provider, "context_length"),
                PositiveInt(provider, "max_completion_tokens"), Has(parameters, "reasoning"),
                Has(parameters, "max_tokens"), Has(parameters, "max_completion_tokens"), expires,
                Has(parameters, "structured_outputs")));
        }
        return ValidateAndSort(models);
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static IReadOnlyList<DirectorCatalogModel> ValidateAndSort(IEnumerable<DirectorCatalogModel> records)
    {
        var today = Today;
        var models = records.Where(m => m != null && IsValidModelId(m.Id) &&
            !m.Id.EndsWith(":batch", StringComparison.OrdinalIgnoreCase) &&
            m.Name is { Length: > 0 and <= 256 } && !m.Name.Any(char.IsControl) &&
            !(m.ExpiresOn is {} end && end <= today))
            .DistinctBy(m => m.Id, StringComparer.Ordinal)
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
        if (models.Length == 0) throw new InvalidDataException("The directory contains no compatible interactive models.");
        return Array.AsReadOnly(models);
    }

    private static JsonElement Property(JsonElement row, string key) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key, out var field) ? field : default;
    private static string? Text(JsonElement row, string key) => Property(row, key) is {ValueKind: JsonValueKind.String} field ? field.GetString() : null;
    private static bool Has(JsonElement array, string value) => array.ValueKind == JsonValueKind.Array &&
        array.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.String && e.GetString() == value);
    private static int? PositiveInt(JsonElement row, string key) => Property(row, key) is {ValueKind: JsonValueKind.Number} field &&
        field.TryGetInt32(out int n) && n > 0 ? n : null;
    private static decimal? PerMillion(JsonElement row, string key)
    {
        var field = Property(row, key);
        string? text = field.ValueKind == JsonValueKind.String ? field.GetString() :
            field.ValueKind == JsonValueKind.Number ? field.GetRawText() : null;
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) &&
            p >= 0 && p <= decimal.MaxValue / 1_000_000 ? p * 1_000_000 : null;
    }

    public static IReadOnlyList<DirectorCatalogModel> Search(IEnumerable<DirectorCatalogModel> models, string query)
    {
        var terms = Words(query);
        if (terms.Length == 0) return models.ToArray();
        return models.Select(m => (Model: m, Words: Words(m.Name + " " + m.Id)))
            .Where(row => terms.All(term => row.Words.Any(word => word.Contains(term, StringComparison.Ordinal))))
            .OrderByDescending(row => row.Model.Id.Equals(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(row => terms.Count(term => row.Words.Contains(term, StringComparer.Ordinal)))
            .ThenByDescending(row => terms.Count(term => row.Words.Any(word => word.StartsWith(term, StringComparison.Ordinal))))
            .ThenBy(row => row.Model.Name, StringComparer.OrdinalIgnoreCase)
            .Select(row => row.Model).ToArray();
    }

    private static string[] Words(string s) =>
        new string(s.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
