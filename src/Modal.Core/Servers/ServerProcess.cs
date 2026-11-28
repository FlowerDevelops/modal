using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Modal.Core.Launch;

namespace Modal.Core.Servers;

public enum ServerState
{
    Stopped,
    Starting,
    Running,
    Stopping,
}

/// <summary>
/// A running server: Java started in the server's folder with its console redirected, so Modal shows the output and
/// sends commands. Recognises the moments that matter from the log (ready, EULA missing, players joining and leaving).
/// </summary>
public sealed partial class ServerProcess
{
    private readonly object _gate = new();
    private readonly HashSet<string> _players = new(StringComparer.OrdinalIgnoreCase);
    private Process? _process;
    private bool _stopRequested;

    public ServerState State { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }

    /// <summary>The "Done (3.2s)!" time, once the server is up.</summary>
    public string? StartupTime { get; private set; }

    public IReadOnlyCollection<string> Players
    {
        get
        {
            lock (_gate) return _players.ToList();
        }
    }

    /// <summary>A line of console output (from any thread).</summary>
    public event Action<string, LogLevel>? Line;

    public event Action<ServerState>? StateChanged;
    public event Action? PlayersChanged;

    /// <summary>The server refused to start because the EULA isn't accepted.</summary>
    public event Action? EulaRequired;

    /// <summary>The process ended; true when nobody asked it to (a crash).</summary>
    public event Action<bool, int>? Exited;

    public bool IsAlive => _process is { HasExited: false };

    public void Start(ManagedServer server, string java)
    {
        if (IsAlive) throw new InvalidOperationException("The server is already running.");
        var c = server.Config;
        if (string.IsNullOrEmpty(c.Launch)) throw new InvalidOperationException("The server software isn't installed yet.");

        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = server.Directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var memory = Math.Max(512, c.MemoryMb);
        psi.ArgumentList.Add($"-Xms{Math.Min(1024, memory)}M");
        psi.ArgumentList.Add($"-Xmx{memory}M");
        psi.ArgumentList.Add("-Dfile.encoding=UTF-8");
        psi.ArgumentList.Add("-Dstdout.encoding=UTF-8");
        psi.ArgumentList.Add("-Dstderr.encoding=UTF-8");
        if (c.JvmArguments is { Length: > 0 } extra)
            foreach (var arg in extra.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) psi.ArgumentList.Add(arg);
        if (c.Launch.StartsWith('@'))
        {
            psi.ArgumentList.Add(c.Launch); // Forge/NeoForge: the installer's argument file
        }
        else
        {
            psi.ArgumentList.Add("-jar");
            psi.ArgumentList.Add(c.Launch);
        }
        psi.ArgumentList.Add("nogui");

        lock (_gate) _players.Clear();
        _stopRequested = false;
        StartupTime = null;
        SetState(ServerState.Starting);
        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start Java.");
        }
        catch
        {
            SetState(ServerState.Stopped);
            throw;
        }
        _process = process;
        StartedAt = DateTimeOffset.Now;
        process.EnableRaisingEvents = true;
        process.OutputDataReceived += (_, e) => OnOutput(e.Data, false);
        process.ErrorDataReceived += (_, e) => OnOutput(e.Data, true);
        process.Exited += (_, _) => OnExited(process);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    /// <summary>Types a command into the server's console (without the leading slash).</summary>
    public bool Send(string command)
    {
        if (_process is not { HasExited: false } process) return false;
        try
        {
            process.StandardInput.WriteLine(command.TrimStart('/'));
            process.StandardInput.Flush();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Saves and stops the server; ends it outright if it hasn't stopped after <paramref name="timeout"/>.</summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        if (_process is not { HasExited: false } process) return;
        _stopRequested = true;
        SetState(ServerState.Stopping);
        Send("stop");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            Kill();
        }
    }

    /// <summary>Ends the process straight away (unsaved changes since the last autosave are lost).</summary>
    public void Kill()
    {
        _stopRequested = true;
        try
        {
            _process?.Kill(entireProcessTree: true);
        }
        catch
        {
            // already gone
        }
    }

    private void OnOutput(string? raw, bool stderr)
    {
        if (raw is null) return;
        var text = Ansi().Replace(raw, "");
        var level = LevelOf(text, stderr);
        Line?.Invoke(text, level);

        if (State == ServerState.Starting && Done().Match(text) is { Success: true } done)
        {
            StartupTime = done.Groups[1].Value;
            SetState(ServerState.Running);
        }
        else if (text.Contains("You need to agree to the EULA", StringComparison.OrdinalIgnoreCase))
        {
            EulaRequired?.Invoke();
        }
        else if (Joined().Match(text) is { Success: true } joined)
        {
            lock (_gate) _players.Add(joined.Groups[1].Value);
            PlayersChanged?.Invoke();
        }
        else if (Left().Match(text) is { Success: true } left)
        {
            lock (_gate) _players.Remove(left.Groups[1].Value);
            PlayersChanged?.Invoke();
        }
        else if (OnlineList().Match(text) is { Success: true } list)
        {
            // The answer to "list": the authoritative set of who's online.
            lock (_gate)
            {
                _players.Clear();
                foreach (var name in list.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    _players.Add(name);
            }
            PlayersChanged?.Invoke();
        }
    }

    private void OnExited(Process process)
    {
        int code;
        try
        {
            code = process.ExitCode;
        }
        catch
        {
            code = -1;
        }
        var crashed = !_stopRequested && code != 0;
        lock (_gate) _players.Clear();
        if (ReferenceEquals(_process, process)) _process = null;
        process.Dispose();
        StartedAt = null;
        SetState(ServerState.Stopped);
        PlayersChanged?.Invoke();
        Exited?.Invoke(crashed, code);
    }

    private void SetState(ServerState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }

    private static LogLevel LevelOf(string text, bool stderr)
    {
        // "[12:00:00] [Server thread/WARN]: …" (vanilla, Forge) and "[12:00:00 WARN]: …" (Paper)
        var head = text.Length > 60 ? text[..60] : text;
        if (head.Contains("ERROR]") || head.Contains("/ERROR") || head.Contains("FATAL")) return LogLevel.Error;
        if (head.Contains("WARN]") || head.Contains("/WARN")) return LogLevel.Warn;
        if (head.Contains("DEBUG]") || head.Contains("/DEBUG")) return LogLevel.Debug;
        if (stderr && text.StartsWith('\t')) return LogLevel.Error; // stack trace lines
        return LogLevel.Info;
    }

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex Ansi();

    [GeneratedRegex(@"Done \(([\d.,]+s)\)!")]
    private static partial Regex Done();

    [GeneratedRegex(@"\]: (?:\[[^\]]*\] )?([A-Za-z0-9_]{2,16}) joined the game")]
    private static partial Regex Joined();

    [GeneratedRegex(@"\]: (?:\[[^\]]*\] )?([A-Za-z0-9_]{2,16}) left the game")]
    private static partial Regex Left();

    [GeneratedRegex(@"There are \d+ (?:of a max of|out of maximum) \d+ players online:\s*(.*)$")]
    private static partial Regex OnlineList();
}
