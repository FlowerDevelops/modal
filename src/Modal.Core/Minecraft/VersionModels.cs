using System.Text.Json;
using System.Text.Json.Serialization;

namespace Modal.Core.Minecraft;

/// <summary>A Mojang-format version file (vanilla, or a loader profile that inherits from one).</summary>
public sealed class VersionInfo
{
    public string Id { get; set; } = "";
    public string? InheritsFrom { get; set; }
    public string? Type { get; set; }
    public string? MainClass { get; set; }
    public string? MinecraftArguments { get; set; }
    public VersionArguments? Arguments { get; set; }
    public AssetIndexInfo? AssetIndex { get; set; }
    public string? Assets { get; set; }
    public Dictionary<string, DownloadArtifact>? Downloads { get; set; }
    public List<Library> Libraries { get; set; } = new();
    public JavaVersionInfo? JavaVersion { get; set; }
    public LoggingSection? Logging { get; set; }

    /// <summary>Kept as text: loader profiles use timestamp formats System.Text.Json won't parse.</summary>
    public string? ReleaseTime { get; set; }

    public int? ComplianceLevel { get; set; }
}

public sealed class VersionArguments
{
    public List<ArgumentEntry>? Game { get; set; }
    public List<ArgumentEntry>? Jvm { get; set; }
}

/// <summary>Either a plain argument string or a rule-gated group of values.</summary>
[JsonConverter(typeof(ArgumentEntryConverter))]
public sealed class ArgumentEntry
{
    public List<Rule>? Rules { get; set; }
    public List<string> Values { get; set; } = new();
}

public sealed class Rule
{
    public string Action { get; set; } = "allow";
    public OsRule? Os { get; set; }
    public Dictionary<string, bool>? Features { get; set; }
}

public sealed class OsRule
{
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? Arch { get; set; }
}

public class DownloadArtifact
{
    public string? Path { get; set; }
    public string? Sha1 { get; set; }
    public long? Size { get; set; }
    public string? Url { get; set; }
}

public sealed class AssetIndexInfo : DownloadArtifact
{
    public string Id { get; set; } = "";
    public long? TotalSize { get; set; }
}

public sealed class Library
{
    public string Name { get; set; } = "";
    public LibraryDownloads? Downloads { get; set; }

    /// <summary>Maven repository base used by Fabric, Quilt and legacy Forge libraries.</summary>
    public string? Url { get; set; }

    public string? Sha1 { get; set; }
    public long? Size { get; set; }
    public List<Rule>? Rules { get; set; }
    public Dictionary<string, string>? Natives { get; set; }
    public ExtractRules? Extract { get; set; }

    /// <summary>Legacy Forge marks server-only libraries with <c>"clientreq": false</c>.</summary>
    public bool? Clientreq { get; set; }
    public bool? Serverreq { get; set; }
}

public sealed class LibraryDownloads
{
    public DownloadArtifact? Artifact { get; set; }
    public Dictionary<string, DownloadArtifact>? Classifiers { get; set; }
}

public sealed class ExtractRules
{
    public List<string>? Exclude { get; set; }
}

public sealed class JavaVersionInfo
{
    public string? Component { get; set; }
    public int MajorVersion { get; set; }
}

public sealed class LoggingSection
{
    public LoggingConfig? Client { get; set; }
}

public sealed class LoggingConfig
{
    public string? Argument { get; set; }
    public LoggingFile? File { get; set; }
    public string? Type { get; set; }
}

public sealed class LoggingFile : DownloadArtifact
{
    public string Id { get; set; } = "";
}

public sealed class AssetIndexFile
{
    public Dictionary<string, AssetObject> Objects { get; set; } = new();

    [JsonPropertyName("virtual")]
    public bool Virtual { get; set; }

    [JsonPropertyName("map_to_resources")]
    public bool MapToResources { get; set; }
}

public sealed class AssetObject
{
    public string Hash { get; set; } = "";
    public long Size { get; set; }
}

internal sealed class ArgumentEntryConverter : JsonConverter<ArgumentEntry>
{
    public override ArgumentEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return new ArgumentEntry { Values = { reader.GetString() ?? "" } };

        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        var entry = new ArgumentEntry();

        if (root.TryGetProperty("rules", out var rules))
            entry.Rules = rules.Deserialize<List<Rule>>(options);

        if (root.TryGetProperty("value", out var value))
        {
            if (value.ValueKind == JsonValueKind.String)
                entry.Values.Add(value.GetString() ?? "");
            else if (value.ValueKind == JsonValueKind.Array)
                entry.Values.AddRange(value.EnumerateArray().Select(v => v.GetString() ?? ""));
        }

        return entry;
    }

    public override void Write(Utf8JsonWriter writer, ArgumentEntry value, JsonSerializerOptions options)
    {
        if (value.Rules is null && value.Values.Count == 1)
        {
            writer.WriteStringValue(value.Values[0]);
            return;
        }

        writer.WriteStartObject();
        if (value.Rules is not null)
        {
            writer.WritePropertyName("rules");
            JsonSerializer.Serialize(writer, value.Rules, options);
        }
        writer.WritePropertyName("value");
        JsonSerializer.Serialize(writer, value.Values, options);
        writer.WriteEndObject();
    }
}
