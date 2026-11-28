using Modal.Core.Launch;
using Modal.Core.Minecraft;

namespace Modal.Core.Loaders;

public enum LoaderType
{
    Vanilla,
    Fabric,
    Forge,
    NeoForge,
    Quilt,
}

public sealed record LoaderVersion(string Version, bool Stable, bool Recommended = false)
{
    public override string ToString() => Version;
}

/// <summary>Everything a loader installer needs from the launcher.</summary>
public sealed class LoaderInstallContext
{
    public required ModalPaths Paths { get; init; }
    public required VersionRepository Versions { get; init; }
    public required GameFiles Files { get; init; }

    /// <summary>Returns the path of the vanilla client jar, downloading it if needed.</summary>
    public required Func<CancellationToken, Task<string>> EnsureClientJar { get; init; }

    /// <summary>Returns a Java executable suitable for this Minecraft version.</summary>
    public required Func<CancellationToken, Task<string>> GetJava { get; init; }

    public IProgress<LaunchProgress>? Progress { get; init; }
    public Action<string>? Log { get; init; }
}

public interface ILoaderProvider
{
    LoaderType Type { get; }

    /// <summary>Versions of this loader for a Minecraft version, newest first.</summary>
    Task<IReadOnlyList<LoaderVersion>> GetVersionsAsync(string minecraftVersion, CancellationToken ct = default);

    /// <summary>Installs the loader and returns the id of the version file it created under versions/.</summary>
    Task<string> InstallAsync(string minecraftVersion, string loaderVersion, LoaderInstallContext context, CancellationToken ct = default);
}

public static class LoaderInfo
{
    public static string DisplayName(LoaderType type) => type switch
    {
        LoaderType.Vanilla => "Vanilla",
        LoaderType.Fabric => "Fabric",
        LoaderType.Forge => "Forge",
        LoaderType.NeoForge => "NeoForge",
        LoaderType.Quilt => "Quilt",
        _ => type.ToString(),
    };
}
