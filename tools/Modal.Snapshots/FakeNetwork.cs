using System.Net;

/// <summary>
/// For `--offline`: while <see cref="Offline"/> is on, every request goes to a proxy that isn't there, so it fails the
/// way it does without internet (connection refused); off, requests go out as usual. Installed as the default proxy
/// before anything is downloaded, and asked again for every request.
/// </summary>
sealed class FakeNetwork : IWebProxy
{
    public static bool Offline { get; set; }

    /// <summary>
    /// Where requests go while offline: nothing listening (refused at once, like no network), or with `--hang` an
    /// address that never answers (they hang, like a dropped connection or a VPN tunnel with the cable out).
    /// </summary>
    public static Uri Target { get; set; } = new("http://127.0.0.1:9");

    public ICredentials? Credentials { get; set; }

    public Uri GetProxy(Uri destination) => Target;

    public bool IsBypassed(Uri host) => !Offline;
}
