using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PeStalUI.Services;

// Visual identity only. A capture never acquires another plugin's controls or processor.
public static class PedalProfile
{
    record Skin(string Color, string[] Aliases);
    static readonly Dictionary<string, Skin> skins = Load();
    public static IReadOnlyList<string> Choices { get; } = ["Auto", .. skins.Keys];
    public static string Color(string name) => skins.GetValueOrDefault(name, skins["Capture"]).Color;

    static Dictionary<string, Skin> Load()
    {
        using var reader = new StreamReader(typeof(PedalProfile).Assembly.GetManifestResourceStream("PedalProfiles")!);
        // The same JSON object is a local script so Studio also opens offline via file://.
        string data = reader.ReadToEnd();
        return JsonSerializer.Deserialize<Dictionary<string, Skin>>(data[data.IndexOf('{')..(data.LastIndexOf('}') + 1)],
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    static string Normalize(string text) => Regex.Replace(
        Regex.Replace(text, "([a-z])([A-Z])", "$1 $2").ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();

    static readonly (string Token, string Family)[] tokens = skins
        .Where(pair => pair.Key != "Capture")
        .SelectMany(pair => pair.Value.Aliases.Append(pair.Key).Append(pair.Key.ToLowerInvariant())
            .Select(alias => (Token: Normalize(alias), Family: pair.Key)))
        .Distinct().OrderByDescending(pair => pair.Token.Length).ToArray();

    static string? Match(string text)
    {
        string padded = " " + Normalize(text) + " ";
        string? result = null;
        foreach (var (token, family) in tokens)
        {
            string phrase = " " + token + " ";
            if (!padded.Contains(phrase, StringComparison.Ordinal)) continue;
            if (result != null && result != family) return "Capture";
            result = family;
            padded = padded.Replace(phrase, " ", StringComparison.Ordinal);
        }
        return result;
    }

    public static string Detect(string stem, JsonElement metadata = default)
    {
        if (metadata.ValueKind == JsonValueKind.Object)
            foreach (string key in new[] { "effect_type", "pedal_type", "gear_type", "gear_model", "name" })
                if (metadata.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String &&
                    Match(field.GetString()!) is { } family) return family;
        return Match(stem) ?? "Capture";
    }

    public static string Read(string folder, string stem)
    {
        try
        {
            if (Path.GetFileName(stem) == stem)
                foreach (var ext in new[] { ".nam", ".aidax", ".json" })
                {
                    string path = Path.Combine(folder, stem + ext);
                    if (!File.Exists(path)) continue;
                    using var file = File.OpenRead(path);
                    if (file.Length > 32 * 1024 * 1024) break;
                    using var doc = JsonDocument.Parse(file);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("metadata", out var meta))
                        return Detect(stem, meta);
                    break;
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return Detect(stem);
    }
}
