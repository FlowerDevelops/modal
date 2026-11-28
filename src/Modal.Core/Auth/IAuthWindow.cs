namespace Modal.Core.Auth;

public enum AuthWindowOutcome
{
    /// <summary>The page went to the redirect address; <see cref="AuthWindowResult.Callback"/> holds it.</summary>
    Callback,

    /// <summary>Microsoft refused the redirect address because it isn't registered for the app.</summary>
    RedirectRejected,

    /// <summary>Microsoft showed another sign-in error page; <see cref="AuthWindowResult.PageText"/> holds its text.</summary>
    PageError,

    /// <summary>The player closed the window.</summary>
    Closed,
}

public sealed record AuthWindowResult(AuthWindowOutcome Outcome, Uri? Callback = null, string? PageText = null);

/// <summary>
/// A browser window the UI provides for signing in. The same window is reused when the sign-in has
/// to be retried with a different redirect address, so the player sees one continuous window.
/// </summary>
public interface IAuthWindow
{
    Task<AuthWindowResult> NavigateAsync(Uri requestUri, Uri redirectUri, CancellationToken ct);
}
