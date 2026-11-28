using System.Runtime.InteropServices;

namespace Modal.Services;

/// <summary>
/// Plays short sounds made in code (Signal Tower's), several at once, with little delay: one Windows wave-out stream,
/// mixed on a background thread a few milliseconds at a time. The device is opened on the first sound and let go
/// again after a couple of quiet seconds, so Modal doesn't hold the audio device (or sit in the volume mixer) for nothing.
/// Elsewhere than Windows, or without an output device, it stays silent.
/// </summary>
public static class SoundMixer
{
    public const int SampleRate = 44100;

    /// <summary>Four buffers of 15 ms: a sound starts within ~30-45 ms of being asked for.</summary>
    private const int BufferSamples = 660;
    private const int BufferCount = 4;

    /// <summary>Overall loudness: these are small sounds beside whatever else is playing.</summary>
    private const float Master = 0.42f;

    private sealed class Voice
    {
        public required float[] Samples;
        public int Position;
        public float Gain;
        public int Delay; // samples of silence first (for arpeggios scheduled together)
    }

    private static readonly object Gate = new();
    private static readonly List<Voice> Voices = new();
    private static Thread? _thread;
    private static bool _broken;

    /// <summary>When set, sounds go here instead of to the speakers (the snapshot tool records them, silently).</summary>
    public static Action<float[], float, double>? Capture { get; set; }

    /// <summary>Whether the output device failed to open (or broke): from then on it stays quiet.</summary>
    public static bool IsBroken => _broken;

    /// <summary>Whether the device is open (a sound played in the last couple of seconds).</summary>
    public static bool IsOpen => _thread is not null;

    /// <summary>Starts <paramref name="samples"/> (mono, <see cref="SampleRate"/>, -1..1) after <paramref name="delaySeconds"/>.</summary>
    public static void Play(float[] samples, float gain = 1, double delaySeconds = 0)
    {
        if (Capture is { } capture)
        {
            capture(samples, gain, delaySeconds);
            return;
        }
        if (_broken || !OperatingSystem.IsWindows() || samples.Length == 0) return;
        lock (Gate)
        {
            if (Voices.Count >= 24) Voices.RemoveAt(0); // a frantic burst never piles up
            Voices.Add(new Voice { Samples = samples, Gain = gain, Delay = (int)(delaySeconds * SampleRate) });
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "Modal sound", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
        }
    }

    private static void Run()
    {
        var output = IntPtr.Zero;
        var headers = new IntPtr[BufferCount];
        var data = new IntPtr[BufferCount];
        var queued = new bool[BufferCount];
        var headerSize = Marshal.SizeOf<WaveHeader>();
        var flagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));
        using var wake = new AutoResetEvent(false);
        var mix = new float[BufferSamples];
        var pcm = new short[BufferSamples];
        try
        {
            var format = new WaveFormat
            {
                FormatTag = 1, // PCM
                Channels = 1,
                SamplesPerSec = SampleRate,
                BitsPerSample = 16,
                BlockAlign = 2,
                AvgBytesPerSec = SampleRate * 2,
            };
            if (waveOutOpen(out output, WaveMapper, ref format, wake.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent) != 0)
            {
                _broken = true; // no output device: stay quiet from now on
                return;
            }
            for (var i = 0; i < BufferCount; i++)
            {
                data[i] = Marshal.AllocHGlobal(BufferSamples * 2);
                headers[i] = Marshal.AllocHGlobal(headerSize);
                Marshal.StructureToPtr(new WaveHeader { Data = data[i], BufferLength = BufferSamples * 2 }, headers[i], false);
                waveOutPrepareHeader(output, headers[i], headerSize);
            }

            var quietSince = Environment.TickCount64;
            while (true)
            {
                for (var i = 0; i < BufferCount; i++)
                {
                    if (queued[i] && (Marshal.ReadInt32(headers[i], flagsOffset) & HeaderDone) == 0) continue;
                    queued[i] = false;
                    lock (Gate)
                    {
                        if (Voices.Count > 0) quietSince = Environment.TickCount64;
                        else if (Environment.TickCount64 - quietSince > 2500)
                        {
                            // Quiet for a while: queue no more silence, and once the last buffer has played, let go.
                            if (queued.Any(q => q)) continue;
                            _thread = null; // the next Play starts a fresh one
                            return;
                        }
                        Mix(mix);
                    }
                    for (var s = 0; s < BufferSamples; s++) pcm[s] = (short)(SoftClip(mix[s] * Master) * 32000);
                    Marshal.Copy(pcm, 0, data[i], BufferSamples);
                    Marshal.WriteInt32(headers[i], flagsOffset, Marshal.ReadInt32(headers[i], flagsOffset) & ~HeaderDone);
                    if (waveOutWrite(output, headers[i], headerSize) == 0) queued[i] = true;
                }
                wake.WaitOne(20);
            }
        }
        catch
        {
            _broken = true; // never let sound get in the way of anything else
            lock (Gate) _thread = null;
        }
        finally
        {
            if (output != IntPtr.Zero)
            {
                waveOutReset(output);
                for (var i = 0; i < BufferCount; i++)
                    if (headers[i] != IntPtr.Zero) waveOutUnprepareHeader(output, headers[i], headerSize);
                waveOutClose(output);
            }
            foreach (var p in headers.Concat(data))
                if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    /// <summary>Adds up what's playing into <paramref name="mix"/> (under the lock) and drops the voices that finished.</summary>
    private static void Mix(float[] mix)
    {
        Array.Clear(mix);
        for (var v = Voices.Count - 1; v >= 0; v--)
        {
            var voice = Voices[v];
            var start = 0;
            if (voice.Delay > 0)
            {
                start = Math.Min(voice.Delay, mix.Length);
                voice.Delay -= start;
            }
            for (var s = start; s < mix.Length && voice.Position < voice.Samples.Length; s++)
                mix[s] += voice.Samples[voice.Position++] * voice.Gain;
            if (voice.Delay == 0 && voice.Position >= voice.Samples.Length) Voices.RemoveAt(v);
        }
    }

    /// <summary>Several sounds at once round off gently instead of clipping harshly.</summary>
    private static float SoftClip(float x) => x is > -0.6f and < 0.6f ? x : MathF.Tanh(x);

    // ------------------------------------------------------------ winmm

    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackEvent = 0x00050000;
    private const int HeaderDone = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public int SamplesPerSec;
        public int AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr Data;
        public int BufferLength;
        public int BytesRecorded;
        public IntPtr User;
        public int Flags;
        public int Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr handle, uint deviceId, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr handle);
}
