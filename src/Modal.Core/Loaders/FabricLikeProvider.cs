using System.Text.Json.Nodes;
using Modal.Core.Launch;
using Modal.Core.Net;

namespace Modal.Core.Loaders;

/// <summary>
/// Fabric and Quilt publish ready-made launcher profiles through their meta servers, so installing
/// them is just a matter of saving that profile; its libraries are downloaded at launch.
/// </summary>
public sealed class FabricLikeProvider : ILoaderProvider
{
    private readonly string _metaBase;

    private FabricLikeProvider(LoaderType type, string metaBase)
    {
        Type = type;
        _metaBase = metaBase;
    }

    public static FabricLikeProvider Fabric() => new(LoaderType.Fabric, "https://meta.fabricmc.net/v2");
    public static FabricLikeProvider Quilt() => new(LoaderType.Quilt, "https://meta.quiltmc.org/v3");

    public LoaderType Type { get; }

    public async Task<IReadOnlyList<LoaderVersion>> GetVersionsAsync(string minecraftVersion, CancellationToken ct = default)
    {
        string json;
        try
        {
            json = await ModalHttp.GetStringAsync($"{_metaBase}/versions/loader/{Uri.EscapeDataString(minecraftVersion)}", ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.BadRequest)
        {
            return Array.Empty<LoaderVersion>();
        }

        var list = new List<LoaderVersion>();
        foreach (var item in JsonNode.Parse(json)?.AsArray() ?? new JsonArray())
        {
            var loader = item?["loader"];
            var version = loader?["version"]?.GetValue<string>();
            if (version is null) continue;
            var stable = loader?["stable"]?.GetValue<bool>() ?? !version.Contains('-');
            list.Add(new LoaderVersion(version, stable));
        }

        // Quilt's meta isn't ordered, so sort explicitly; the newest stable build is recommended.
        list = list.DistinctBy(v => v.Version)
                   .OrderByDescending(v => v.Version, Util.VersionComparer.Instance)
                   .ToList();
        var recommended = list.FirstOrDefault(v => v.Stable);
        return list.Select(v => v == recommended ? v with { Recommended = true } : v).ToList();
    }

    public async Task<string> InstallAsync(string minecraftVersion, string loaderVersion, LoaderInstallContext context, CancellationToken ct = default)
    {
        context.Progress?.Report(new LaunchProgress($"Installing {LoaderInfo.DisplayName(Type)} {loaderVersion}"));

        var url = $"{_metaBase}/versions/loader/{Uri.EscapeDataString(minecraftVersion)}/{Uri.EscapeDataString(loaderVersion)}/profile/json";
        var json = await ModalHttp.GetStringAsync(url, ct);
        var id = JsonNode.Parse(json)?["id"]?.GetValue<string>()
                 ?? throw new InvalidDataException($"{Type} profile has no id.");
        var path = context.Paths.VersionJson(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, json, ct);
        return id;
    }
}
