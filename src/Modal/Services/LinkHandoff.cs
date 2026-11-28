using System.IO.Pipes;
using System.Text;

namespace Modal.Services;

/// <summary>
/// Gets a <c>modal://</c> link to the Modal that's already open. Windows starts a new Modal.exe for every link; when one
/// is running, the new one hands the link over through a named pipe (this Windows user's only) and quits, and the open
/// one shows it. The first Modal listens for as long as it runs.
/// </summary>
public static class LinkHandoff
{
    /// <summary>
    /// The same in every Modal this Windows user starts (string.GetHashCode isn't: it differs per process, which left
    /// each Modal listening on a pipe no other could find, so a link opened a second window).
    /// </summary>
    private static readonly string PipeName = "Modal.Links." + string.Concat(
        $"{Environment.UserDomainName}.{Environment.UserName}".Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));

    /// <summary>Raised on the listening Modal, on a background thread, with each link handed over.</summary>
    public static event Action<string>? Received;

    /// <summary>Gives the link to the Modal that's open. False when none is (this one goes on starting).</summary>
    public static bool TrySend(string link)
    {
        try
        {
            // This process was just started by the browser, so Windows lets it bring a window forward; the open Modal
            // isn't, until it's allowed to: then it comes to the front with the link instead of flashing in the taskbar.
            if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(AnyProcess);
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout: 1500);
            var bytes = Encoding.UTF8.GetBytes(link);
            pipe.Write(bytes);
            pipe.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private const int AnyProcess = -1; // ASFW_ANY

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Starts listening (once) for links from later starts.</summary>
    public static void Listen()
    {
        if (_listening) return;
        _listening = true;
        var thread = new Thread(Loop) { IsBackground = true, Name = "Modal links" };
        thread.Start();
    }

    private static bool _listening;

    private static void Loop()
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                // A link is short; anything longer isn't one.
                var buffer = new char[4096];
                var read = reader.ReadBlock(buffer, 0, buffer.Length);
                var text = new string(buffer, 0, read).Trim();
                if (ModalLink.IsLink(text)) Received?.Invoke(text);
            }
            catch (IOException)
            {
                // Another Modal already listens (two started at once), or a sender went away: wait and try again.
                Thread.Sleep(2000);
            }
            catch (Exception)
            {
                Thread.Sleep(2000);
            }
        }
    }
}
