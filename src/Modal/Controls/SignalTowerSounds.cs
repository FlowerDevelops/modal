using Modal.Services;

namespace Modal.Controls;

/// <summary>
/// Signal Tower's sounds, made in code (no files): short, soft and in tune with each other, all in one key (C major
/// pentatonic, so any of them can sound together). Each takes a few thousand samples to make, so they're made when
/// played; nothing is kept.
/// <list type="bullet">
/// <item>Feedback lands within ~40 ms of the click, the window in which a sound still feels caused by it.</item>
/// <item>A streak of perfect drops climbs the scale note by note: each one is a little better than the last, and the next
///   one is something to want (escalating rewards, as in Peggle's and Tetris Effect's streaks).</item>
/// <item>Rare rewards (a boost block, a new signal bar, a new best) get their own, bigger sounds, kept rare so they stay
///   special. Unexpected rewards are what dopamine neurons answer most strongly (Schultz, 1997).</item>
/// <item>Misses are quiet and soft: a gentle fall, never a buzzer, so losing doesn't sting and another round is easy.</item>
/// </list>
/// </summary>
public static class SignalTowerSounds
{
    private const int Rate = SoundMixer.SampleRate;

    /// <summary>C major pentatonic in semitones from C5, two octaves: where streak notes and arpeggios come from.</summary>
    private static readonly int[] Pentatonic = { 0, 2, 4, 7, 9, 12, 14, 16, 19, 21, 24 };

    private static double Note(int semitonesFromC5) => 523.25 * Math.Pow(2, semitonesFromC5 / 12.0);

    private static readonly Random Noise = new(17);

    // ------------------------------------------------------------ the sounds

    /// <summary>A block set down: a soft wooden knock, a touch higher the taller the tower (a sense of climbing).</summary>
    public static void Place(int height)
    {
        var lift = 1 + Math.Min(height, 40) * 0.006;
        SoundMixer.Play(Knock(lift), 0.85f);
    }

    /// <summary>Overhang breaking off: a short crumble, bigger for a bigger piece.</summary>
    public static void Chop(double width)
    {
        var size = Math.Clamp(width / 120, 0.25, 1);
        SoundMixer.Play(Crumble(size), (float)(0.35 + size * 0.35));
    }

    /// <summary>A perfect drop: a bell on the next note up the scale for each one in a row.</summary>
    public static void Perfect(int streak)
    {
        var note = Pentatonic[Math.Clamp(streak - 1, 0, Pentatonic.Length - 1)];
        SoundMixer.Play(Knock(1.15), 0.5f);
        SoundMixer.Play(Bell(Note(note), 0.55, brightness: Math.Min(streak, 6) / 6.0), 0.8f + Math.Min(streak, 6) * 0.04f);
    }

    /// <summary>Not perfect, but very nearly: a small rising "almost" (near misses keep people trying; Clark et al., 2009).</summary>
    public static void Close() => SoundMixer.Play(Glide(Note(7), Note(9), 0.09, 0.35), 0.3f);

    /// <summary>The tower widening again after a streak: a quick upward sparkle.</summary>
    public static void Grow()
    {
        int[] notes = { 12, 16, 19, 24 };
        for (var i = 0; i < notes.Length; i++)
            SoundMixer.Play(Bell(Note(notes[i]), 0.22, brightness: 1), 0.42f, 0.045 * i + 0.06);
    }

    /// <summary>Another signal bar: a rising major arpeggio, higher for each bar.</summary>
    public static void SignalBar(int bars)
    {
        var root = (bars - 1) * 2;
        int[] steps = { 0, 4, 7, 12 };
        for (var i = 0; i < steps.Length; i++)
            SoundMixer.Play(Pluck(Note(root + steps[i] - 12), i == steps.Length - 1 ? 0.6 : 0.25), 0.6f, 0.075 * i + 0.05);
    }

    /// <summary>A boost block landed: the familiar two-note coin (a fourth up), bright and short.</summary>
    public static void Boost()
    {
        SoundMixer.Play(Pluck(Note(11), 0.09, square: true), 0.62f);
        SoundMixer.Play(Pluck(Note(16), 0.45, square: true), 0.62f, 0.08);
        SoundMixer.Play(Bell(Note(28), 0.5, brightness: 1), 0.3f, 0.08);
    }

    /// <summary>Past the best score mid-round: a little fanfare, the moment it happens.</summary>
    public static void NewBest()
    {
        int[] notes = { 0, 4, 7, 12 };
        double[] lengths = { 0.12, 0.12, 0.12, 0.7 };
        for (var i = 0; i < notes.Length; i++)
        {
            SoundMixer.Play(Pluck(Note(notes[i]), lengths[i]), 0.62f, 0.1 * i);
            SoundMixer.Play(Bell(Note(notes[i] + 12), lengths[i] + 0.2, brightness: 0.6), 0.28f, 0.1 * i);
        }
    }

    /// <summary>The block missed: a soft falling tone, quiet. Losing shouldn't hurt.</summary>
    public static void Miss() => SoundMixer.Play(Glide(330, 165, 0.42, 0.9), 0.32f);

    /// <summary>A round starting: a light whoosh up.</summary>
    public static void Start() => SoundMixer.Play(Glide(Note(-12), Note(0), 0.12, 0.5), 0.4f);

    // ------------------------------------------------------------ Haunted Hollow (the game on Halloween)

    /// <summary>The ghost floating up: a short, soft whoosh, quiet since it's heard on every tap.</summary>
    public static void Flap() => SoundMixer.Play(Glide(Note(-10), Note(-3), 0.08, 1), 0.16f);

    /// <summary>A round of Haunted Hollow starting: a ghostly "oooh", two soft tones sliding down a minor third.</summary>
    public static void Haunt()
    {
        SoundMixer.Play(Glide(Note(-5), Note(-8), 0.55, 1), 0.26f);
        SoundMixer.Play(Glide(Note(-1), Note(-5), 0.55, 1), 0.16f, 0.04);
    }

    // ------------------------------------------------------------ making them

    /// <summary>A pitched knock: a sine dropping fast in pitch, with a click of noise on top.</summary>
    private static float[] Knock(double lift)
    {
        var length = (int)(Rate * 0.13);
        var samples = new float[length];
        var phase = 0.0;
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / Rate;
            var frequency = (95 + 170 * Math.Exp(-t * 38)) * lift;
            phase += 2 * Math.PI * frequency / Rate;
            var body = Math.Sin(phase) * Math.Exp(-t * 26);
            var click = (Noise.NextDouble() * 2 - 1) * Math.Exp(-t * 420) * 0.35;
            samples[i] = (float)((body + click) * Attack(t, 0.002) * Release(t, 0.13, 0.015));
        }
        return samples;
    }

    /// <summary>Crumbling: noise, darkened and fading fast, over a low thud.</summary>
    private static float[] Crumble(double size)
    {
        var length = (int)(Rate * (0.12 + 0.12 * size));
        var samples = new float[length];
        double low = 0, phase = 0;
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / Rate;
            low += ((Noise.NextDouble() * 2 - 1) - low) * 0.18; // a one-pole low-pass: grit, not hiss
            phase += 2 * Math.PI * (70 + 40 * Math.Exp(-t * 30)) / Rate;
            var grains = low * Math.Exp(-t * (30 - size * 12)) * (0.6 + 0.4 * Math.Sin(t * 260));
            var thud = Math.Sin(phase) * Math.Exp(-t * 22) * 0.5;
            samples[i] = (float)((grains * 1.8 + thud) * Attack(t, 0.003) * Release(t, (double)length / Rate, 0.015));
        }
        return samples;
    }

    /// <summary>A bell: a fundamental with slightly stretched overtones that fade faster, so it rings clean.</summary>
    private static float[] Bell(double frequency, double seconds, double brightness)
    {
        var length = (int)(Rate * seconds);
        var samples = new float[length];
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / Rate;
            var w = 2 * Math.PI * frequency * t;
            var tone = Math.Sin(w) * Math.Exp(-t * 5.5)
                       + Math.Sin(w * 2.0) * 0.45 * Math.Exp(-t * 9) * (0.5 + brightness * 0.5)
                       + Math.Sin(w * 3.01) * 0.22 * Math.Exp(-t * 14) * brightness
                       + Math.Sin(w * 4.2) * 0.1 * Math.Exp(-t * 22) * brightness;
            samples[i] = (float)(tone * 0.6 * Attack(t, 0.003) * Release(t, seconds, 0.05));
        }
        return samples;
    }

    /// <summary>A plucked tone: a triangle (or a soft square, for the coin) with a quick decay and a little vibrato.</summary>
    private static float[] Pluck(double frequency, double seconds, bool square = false)
    {
        var length = (int)(Rate * (seconds + 0.08));
        var samples = new float[length];
        var phase = 0.0;
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / Rate;
            phase += frequency * (1 + 0.004 * Math.Sin(t * 2 * Math.PI * 6) * Math.Min(1, t * 4)) / Rate;
            var p = phase - Math.Floor(phase);
            var wave = square
                ? Math.Tanh(Math.Sin(2 * Math.PI * p) * 2.2) * 0.6
                : 1 - 4 * Math.Abs(p - 0.5);
            var decay = Math.Exp(-t * (seconds > 0.3 ? 4 : 9));
            samples[i] = (float)(wave * decay * Attack(t, 0.004) * Release(t, seconds + 0.08, 0.06));
        }
        return samples;
    }

    /// <summary>A sine sliding from one pitch to another.</summary>
    private static float[] Glide(double from, double to, double seconds, double softness)
    {
        var length = (int)(Rate * seconds);
        var samples = new float[length];
        var phase = 0.0;
        for (var i = 0; i < length; i++)
        {
            var t = (double)i / Rate;
            var k = t / seconds;
            phase += 2 * Math.PI * (from * Math.Pow(to / from, k)) / Rate;
            var tone = Math.Sin(phase) + Math.Sin(phase * 2) * 0.2 * (1 - softness);
            samples[i] = (float)(tone * Attack(t, 0.01) * Release(t, seconds, seconds * 0.6));
        }
        return samples;
    }

    private static double Attack(double t, double seconds) => t >= seconds ? 1 : t / seconds;

    private static double Release(double t, double length, double seconds) =>
        t <= length - seconds ? 1 : Math.Max(0, (length - t) / seconds);
}
