namespace Modal.Core.Settings;

/// <summary>
/// Discord's activity status ("rich presence") for Modal: whether it's on, and what it says. The two lines are written
/// with words in braces that are filled in while you play (see <see cref="Modal.Core.Discord.PresenceText"/>).
/// </summary>
public sealed class DiscordPresenceSettings
{
    public const string DefaultDetails = "{instance}";
    public const string DefaultState = "{loader} {version}[ · on {server}]";
    public const string DefaultIdle = "Picking what to play";

    public bool Enabled { get; set; }

    /// <summary>The first line under the name, while a game runs.</summary>
    public string Details { get; set; } = DefaultDetails;

    /// <summary>The second line, while a game runs.</summary>
    public string State { get; set; } = DefaultState;

    /// <summary>The time since the game started ("12:34 elapsed").</summary>
    public bool ShowElapsed { get; set; } = true;

    /// <summary>While Modal is open and nothing is running: show <see cref="IdleText"/> rather than nothing.</summary>
    public bool ShowWhileIdle { get; set; }

    public string IdleText { get; set; } = DefaultIdle;

    /// <summary>An optional button under it for others (a server's site, a modpack's page). Both or neither.</summary>
    public string? ButtonLabel { get; set; }

    public string? ButtonUrl { get; set; }

    /// <summary>
    /// Another Discord application to show as instead of Modal's (its name is the "Playing …" title, e.g. one called
    /// "Minecraft"). Null: Modal's own.
    /// </summary>
    public string? ApplicationId { get; set; }
}
