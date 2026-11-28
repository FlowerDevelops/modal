using System.Reflection;
using Modal.Core.Modules;
using Modal.Core.Util;

namespace Modal.Services;

/// <summary>
/// Discover › Modules: the modules that come with Modal (src/Modal/ModuleCatalog, one folder each, listed in
/// catalog.json). They're read like any other module, and adding one goes through the same review of what it may do.
/// </summary>
public static class ModuleCatalog
{
    public sealed record Entry(ModuleSource Source, IReadOnlyList<string> Tags);

    private sealed record Listing(string Folder, List<string>? Tags);

    private static IReadOnlyList<Entry>? _all;

    public static IReadOnlyList<Entry> All => _all ??= Load();

    /// <summary>
    /// Whether this is exactly a module that comes with Modal: the same id, version and code. The check mark is earned by
    /// that alone, never by what a module says about itself (anyone can write "author": "Modal").
    /// </summary>
    public static bool IsVerified(ModuleSource source) => All.Any(e => e.Source.Manifest.Id == source.Manifest.Id
        && e.Source.Manifest.Version == source.Manifest.Version && e.Source.Code == source.Code);

    /// <summary>Ids under app.modal. are Modal's: a file using one that isn't the real thing is turned down.</summary>
    public static ModuleSource RefuseImpostor(ModuleSource source) =>
        source.Manifest.Id.StartsWith("app.modal.", StringComparison.Ordinal) && !IsVerified(source)
            ? throw new ModuleException("That id belongs to a module that comes with Modal, and this isn't it.")
            : source;

    private static IReadOnlyList<Entry> Load()
    {
        var list = new List<Entry>();
        var listings = ModalJson.Deserialize<List<Listing>>(Read("catalog.json") ?? "[]") ?? new();
        foreach (var listing in listings)
        {
            try
            {
                var manifest = ModuleManifest.Parse(Read($"{listing.Folder}/module.json") ?? throw new ModuleException("missing module.json"));
                var code = Read($"{listing.Folder}/{manifest.Main}") ?? throw new ModuleException($"missing {manifest.Main}");
                list.Add(new Entry(new ModuleSource(manifest, code), listing.Tags ?? new()));
            }
            catch (ModuleException ex)
            {
                UsageLog.Note("modules", $"catalog entry {listing.Folder} left out: {ex.Message}");
            }
        }
        return list;
    }

    private static string? Read(string path)
    {
        // Resource names keep the folder's separator as it was on the PC that built Modal
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.Replace('\\', '/').Equals("Modal.ModuleCatalog/" + path, StringComparison.OrdinalIgnoreCase));
        if (name is null) return null;
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimStart('﻿');
    }
}
