using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GoPrevis;

public sealed record AiModelPreset(string Id, string Name, string Provider, string Model, bool IsBudget);

public sealed class AiConnectionSettings
{
    public const string DefaultProfile = "openai/gpt-6.2-sol";
    public const string CustomProfile = "custom";
    /// <summary>The model Marvin runs on this computer: no key, no price.</summary>
    public const string LocalProvider = "marvin", LocalProfile = "local:marvin";
    const string Luna = "openai/gpt-6-luna";
    const string OpenAiDirect = "direct:openai/gpt-6-luna";
    const string GoogleDirect = "direct:google/gemini-3.8-flash";

    static AiModelPreset Router(string id, string name, bool budget = false) =>
        new(id, name, "openrouter", id, budget);

    public static IReadOnlyList<AiModelPreset> Presets { get; } = Array.AsReadOnly(new[] {
        Router("openai/gpt-6.2-astra", "GPT-6.2 Astra"),
        Router(DefaultProfile, "GPT-6.2 Sol"),
        Router("anthropic/claude-fable-5.2", "Claude Fable 5.2"),
        Router("google/gemini-4-neon", "Gemini 4 Neon"),
        Router(Luna, "GPT-6 Luna", true),
        Router("anthropic/claude-haiku-5.5", "Claude Haiku 5.5", true),
        Router("google/gemini-3.8-flash", "Gemini 3.8 Flash", true),
        new AiModelPreset(OpenAiDirect, "GPT-6 Luna", "openai", "gpt-6-luna", true),
        new AiModelPreset(GoogleDirect, "Gemini 3.8 Flash", "gemini", "gemini-3.8-flash", true),
        // Marvin decides which model this is, so a paused request resumes with whichever it runs.
        new AiModelPreset(LocalProfile, "Local", LocalProvider, "local-model", false)
    });

    public string ProfileId { get; set; } = DefaultProfile;
    public string CustomModel { get; set; } = "";
    public string? CustomDisplayName { get; set; }
    /// <summary>Use the external Vividia credential already available on this computer.</summary>
    public bool UseVividia { get; set; }
    public decimal MaxEstimatedUsd { get; set; }
    public int MaxRequests { get; set; }
    /// <summary>Marvin's address; empty finds it on this computer.</summary>
    public string MarvinAddress { get; set; } = "";
    public string MarvinThinking { get; set; } = MarvinConnection.Thorough;

    AiModelPreset? Preset => Presets.FirstOrDefault(p => p.Id == ProfileId);
    [JsonIgnore] public bool IsCustom => ProfileId == CustomProfile;
    [JsonIgnore] public bool IsLocal => Provider == LocalProvider;
    [JsonIgnore] public string Provider => IsCustom ? "openrouter" : Preset?.Provider ?? "";
    [JsonIgnore] public string Model => IsCustom ? CustomModel : Preset?.Model ?? "";
    [JsonIgnore] public string DisplayName => IsCustom
        ? (string.IsNullOrWhiteSpace(CustomDisplayName) ? CustomModel : CustomDisplayName)
        : Preset?.Name ?? ProfileId;

    public void SelectCustom(string id, string? displayName = null)
    {
        if (!DirectorModelCatalog.IsValidModelId(id))
            throw new ArgumentException("Choose a valid model from the OpenRouter catalog.", nameof(id));
        ProfileId = CustomProfile;
        CustomModel = id;
        CustomDisplayName = displayName?.Trim();
    }

    static string LegacyProfile(int selection, bool hasDefaultsRevision) => selection switch {
        0 => hasDefaultsRevision ? Luna : DefaultProfile,
        1 => OpenAiDirect,
        2 => GoogleDirect,
        3 => CustomProfile,
        4 => DefaultProfile,
        _ => Luna
    };

    public static AiConnectionSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            string text = File.ReadAllText(path);
            var value = JsonSerializer.Deserialize<AiConnectionSettings>(text) ?? new();
            using var stored = JsonDocument.Parse(text);
            var root = stored.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new();
            if (!root.TryGetProperty(nameof(ProfileId), out _) && root.TryGetProperty("Selection", out var old)
                && old.ValueKind == JsonValueKind.Number && old.TryGetInt32(out int index))
            {
                value.ProfileId = LegacyProfile(index, root.TryGetProperty("DefaultsRevision", out _));
                if (value.IsCustom && !root.TryGetProperty(nameof(CustomModel), out _)) value.CustomModel = Luna;
            }
            // A retired built-in router profile keeps its exact model identifier.
            if (!string.IsNullOrEmpty(value.ProfileId) && value.Preset == null && !value.IsCustom &&
                DirectorModelCatalog.IsValidModelId(value.ProfileId) &&
                !value.ProfileId.StartsWith("direct:", StringComparison.Ordinal) && value.ProfileId.Contains('/'))
                value.SelectCustom(value.ProfileId, value.ProfileId);
            return value;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        { return new(); }
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(staging, JsonSerializer.Serialize(this));
            File.Move(staging, path, true);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
    }
}
