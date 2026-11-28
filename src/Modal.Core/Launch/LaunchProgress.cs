namespace Modal.Core.Launch;

/// <summary>A progress update while preparing a game: a short stage description and an optional fraction.</summary>
public readonly record struct LaunchProgress(string Stage, double? Fraction = null, string? Detail = null);
