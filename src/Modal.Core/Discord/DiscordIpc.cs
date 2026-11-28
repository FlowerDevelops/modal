using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Modal.Core.Discord;

/// <summary>Discord said no (a wrong application id, a malformed status), with its own words.</summary>
public sealed class DiscordException(string message) : Exception(message);

/// <summary>
/// Talks to the Discord app on this PC the way games do: over its local pipe ("discord-ipc-0" to 9), a handshake with
/// an application id, then SET_ACTIVITY. Nothing goes over the internet from here; Discord itself shares the status.
/// Each message is a little-endian opcode and length, then JSON.
/// </summary>
public sealed class DiscordIpc : IAsyncDisposable
{
    private const int Handshake = 0, Frame = 1, Close = 2;

    private readonly Stream _stream;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private DiscordIpc(Stream stream, string? userName)
    {
        _stream = stream;
        UserName = userName;
    }

    /// <summary>The pipes' name before their number. Tests point it at a stand-in, to leave a real Discord alone.</summary>
    public static string PipeName { get; set; } = "discord-ipc-";

    /// <summary>The Discord account it's connected to (its display name), as Discord said in its greeting.</summary>
    public string? UserName { get; }

    /// <summary>
    /// Connects to the running Discord app. Null when none is running (or none answers); throws
    /// <see cref="DiscordException"/> when Discord refuses the application id.
    /// </summary>
    public static async Task<DiscordIpc?> ConnectAsync(string applicationId, CancellationToken ct = default)
    {
        for (var i = 0; i < 10; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (await OpenAsync(i, ct) is not { } stream) continue;
            try
            {
                await WriteAsync(stream, Handshake, new JsonObject { ["v"] = 1, ["client_id"] = applicationId }, ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var (op, reply) = await ReadAsync(stream, timeout.Token);
                if (op == Close || reply?["evt"]?.GetValue<string>() == "ERROR")
                    throw new DiscordException(ErrorText(reply) ?? "Discord didn't accept the application.");
                var user = reply?["data"]?["user"];
                var name = user?["global_name"]?.GetValue<string?>() ?? user?["username"]?.GetValue<string?>();
                return new DiscordIpc(stream, name);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or JsonException && !ct.IsCancellationRequested)
            {
                await stream.DisposeAsync(); // that pipe went quiet: try the next
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }
        return null;
    }

    /// <summary>Shows this status (null clears it). Throws <see cref="IOException"/> once Discord has gone.</summary>
    public async Task SetActivityAsync(JsonObject? activity, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await WriteAsync(_stream, Frame, new JsonObject
            {
                ["cmd"] = "SET_ACTIVITY",
                ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = activity },
                ["nonce"] = Guid.NewGuid().ToString("N"),
            }, ct);
            // Each command gets an answer; read it, so they don't pile up in the pipe (and to hear about a bad status).
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var (op, reply) = await ReadAsync(_stream, timeout.Token);
            if (op == Close) throw new IOException("Discord closed the connection.");
            if (reply?["evt"]?.GetValue<string?>() == "ERROR") throw new DiscordException(ErrorText(reply) ?? "Discord didn't take the status.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await _stream.DisposeAsync(); }
        catch { /* already gone */ }
        _gate.Dispose();
    }

    private static string? ErrorText(JsonNode? reply) => reply?["data"]?["message"]?.GetValue<string?>() ?? reply?["message"]?.GetValue<string?>();

    private static async Task<Stream?> OpenAsync(int index, CancellationToken ct)
    {
        var name = PipeName + index;
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(200, ct);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync();
                return null;
            }
        }

        // Linux and macOS: a socket in the runtime or temporary folder (and Flatpak's and Snap's, for those Discords).
        var roots = new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" }.Select(Environment.GetEnvironmentVariable)
            .Append("/tmp").OfType<string>().Distinct();
        foreach (var root in roots)
            foreach (var path in new[] { name, "app/com.discordapp.Discord/" + name, "snap.discord/" + name }.Select(p => Path.Combine(root, p)))
            {
                if (!File.Exists(path)) continue;
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (SocketException)
                {
                    socket.Dispose();
                }
            }
        return null;
    }

    private static async Task WriteAsync(Stream stream, int op, JsonNode body, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        var frame = new byte[8 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), json.Length);
        json.CopyTo(frame, 8);
        await stream.WriteAsync(frame, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<(int Op, JsonNode? Body)> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct);
        var op = BinaryPrimitives.ReadInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 1 << 20) throw new IOException("Discord sent something unexpected.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct);
        return (op, length == 0 ? null : JsonNode.Parse(body));
    }
}
