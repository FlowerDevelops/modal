namespace Modal.Core.Mods;

/// <summary>A Java server listed on Modrinth, with what Modrinth last saw of it.</summary>
/// <param name="PlayersOnline">Null when Modrinth's last ping got no answer.</param>
/// <param name="VerifiedPlays">Players who really joined it through Modrinth in the last two weeks.</param>
/// <param name="PackProjectId">The modpack it needs (null: an ordinary game joins).</param>
public sealed record ModrinthServer(
    string ProjectId,
    string Slug,
    string Name,
    string Summary,
    string? IconUrl,
    string Address,
    IReadOnlyList<string> Categories,
    int? PlayersOnline,
    int? PlayersMax,
    string? VersionName,
    int VerifiedPlays,
    string? PackProjectId,
    string? PackVersionId,
    string? PackName,
    string? GameVersion)
{
    public string WebUrl => $"https://modrinth.com/server/{Slug}";
}

public sealed record ModrinthServerPage(IReadOnlyList<ModrinthServer> Servers, int TotalHits);

/// <param name="Tags">Each group: any one of its categories.</param>
/// <param name="Content">"vanilla" or "modpack" (null: both).</param>
/// <param name="Sort">"plays", "players", "newest" or "updated".</param>
public sealed record ModrinthServerQuery(
    string Text,
    IReadOnlyList<IReadOnlyList<string>> Tags,
    bool OnlineOnly,
    string? Content,
    string Sort,
    int Offset,
    int Limit);
