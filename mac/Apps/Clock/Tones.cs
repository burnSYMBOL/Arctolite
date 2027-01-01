namespace Arctolite.UI.Apps.Clock;

/// <summary>
/// Arctolite's own alarm and ring sounds, worked out note by note: ten urgent alarms and ten softer, melodic rings. Each
/// is a short pattern repeated for 28 seconds, because macOS plays at most 30 seconds with a notification; in the app it loops.
/// </summary>
public static class Tones
{
    const int Rate = 22050; const double Length = 28;
    enum Voice { Beep, Bell, Wood, Soft, Pluck }
    /// <summary>A pattern: its length in seconds, its voice, and notes as (second, MIDI note, seconds, loudness).</summary>
    sealed record Pattern(double Bar, Voice Voice, params (double At, int Note, double For, double Loud)[] Notes);

    static (double, int, double, double) N(double at, int note, double len = 0.12, double loud = 1) => (at, note, len, loud);
    static readonly Dictionary<string, Pattern> All = new()
    {
        ["Alarm01"] = new(1.4, Voice.Beep, N(0, 84), N(0.16, 84), N(0.32, 84), N(0.48, 84)),
        ["Alarm02"] = new(1.6, Voice.Bell, N(0, 83, 0.5), N(0.2, 88, 0.5), N(0.4, 91, 0.6), N(0.8, 88, 0.6)),
        ["Alarm03"] = new(1.0, Voice.Beep, N(0, 81, 0.25), N(0.5, 88, 0.25)),
        ["Alarm04"] = new(2.0, Voice.Wood, N(0, 76), N(0.15, 79), N(0.3, 83), N(0.45, 88), N(0.6, 83), N(0.75, 79), N(1.0, 88), N(1.15, 88)),
        ["Alarm05"] = new(1.75, Voice.Bell, N(0, 93, 0.3), N(0.12, 93, 0.3), N(0.24, 93, 0.3), N(0.75, 86, 0.3), N(0.87, 86, 0.3), N(0.99, 86, 0.3)),
        ["Alarm06"] = new(1.4, Voice.Beep, N(0, 72, 0.1), N(0.12, 76, 0.1), N(0.24, 79, 0.1), N(0.36, 84, 0.2), N(0.7, 84, 0.1), N(0.84, 84, 0.1)),
        ["Alarm07"] = new(0.7, Voice.Wood, N(0, 91), N(0.1, 91), N(0.2, 91, 0.12, 0.7)),
        ["Alarm08"] = new(2.8, Voice.Pluck, N(0, 69, 0.4), N(0.2, 73, 0.4), N(0.4, 76, 0.4), N(0.6, 81, 0.5), N(1.0, 76, 0.4), N(1.2, 81, 0.4), N(1.4, 85, 0.7)),
        ["Alarm09"] = new(2.0, Voice.Beep, N(0, 79, 0.45), N(0.5, 74, 0.45), N(1.0, 79, 0.45)),
        ["Alarm10"] = new(1.0, Voice.Bell, N(0, 96, 0.2), N(0.125, 91, 0.2), N(0.25, 96, 0.2), N(0.375, 91, 0.2)),
        ["Ring01"] = new(3.5, Voice.Soft, N(0, 67, 0.5), N(0.3, 72, 0.5), N(0.6, 76, 0.5), N(0.9, 79, 0.9), N(1.7, 76, 0.5), N(2.0, 72, 0.9)),
        ["Ring02"] = new(2.8, Voice.Wood, N(0, 79, 0.2), N(0.2, 83, 0.2), N(0.4, 86, 0.2), N(0.8, 83, 0.2), N(1.0, 86, 0.2), N(1.2, 91, 0.3)),
        ["Ring03"] = new(4.0, Voice.Bell, N(0, 76, 1.2), N(0.7, 72, 1.2), N(1.4, 79, 1.6), N(2.4, 74, 1.4)),
        ["Ring04"] = new(2.0, Voice.Pluck, N(0, 81, 0.3), N(0.15, 86, 0.3), N(0.5, 81, 0.3), N(0.65, 86, 0.3), N(1.0, 90, 0.6)),
        ["Ring05"] = new(3.5, Voice.Soft, N(0, 74, 0.35), N(0.35, 78, 0.35), N(0.7, 81, 0.7), N(1.4, 86, 0.35), N(1.75, 81, 0.9)),
        ["Ring06"] = new(2.8, Voice.Pluck, N(0, 72, 0.3), N(0.25, 79, 0.3), N(0.5, 76, 0.3), N(0.75, 84, 0.5), N(1.4, 79, 0.3), N(1.65, 84, 0.5)),
        ["Ring07"] = new(4.0, Voice.Soft, N(0, 64, 1.2), N(0.05, 71, 1.2, 0.7), N(1.2, 67, 1.2), N(1.25, 74, 1.2, 0.7), N(2.4, 72, 1.2)),
        ["Ring08"] = new(1.75, Voice.Wood, N(0, 84, 0.15), N(0.17, 81, 0.15), N(0.34, 77, 0.15), N(0.51, 81, 0.15), N(0.85, 84, 0.25)),
        ["Ring09"] = new(4.0, Voice.Bell, N(0, 79, 0.9), N(0.5, 84, 0.9), N(1.0, 83, 0.9), N(1.5, 79, 1.4), N(2.5, 76, 1.2)),
        ["Ring10"] = new(2.0, Voice.Pluck, N(0, 88, 0.25), N(0.125, 84, 0.25), N(0.25, 88, 0.25), N(0.375, 91, 0.4), N(1.0, 88, 0.25), N(1.125, 91, 0.5)),
    };
    public static IEnumerable<string> Keys => All.Keys;
    /// <summary>The short sound between two steps of an interval (not one to choose).</summary>
    public const string Step = "Step";
    static readonly Pattern Short = new(1.8, Voice.Bell, N(0, 84, 0.8), N(0.22, 88, 0.8), N(0.44, 91, 1.2));

    static double Sound(Voice v, double f, double t, double length)
    {
        double S(double mul) => Math.Sin(2 * Math.PI * f * mul * t);
        return v switch
        {
            Voice.Beep => (S(1) + 0.35 * S(3) + 0.12 * S(5)) * 0.7 * Math.Min(1, (length - t) / 0.02),
            Voice.Bell => (S(1) * Math.Exp(-3.2 * t) + 0.45 * S(2.76) * Math.Exp(-6 * t) + 0.2 * S(5.4) * Math.Exp(-11 * t)) * 0.8,
            Voice.Wood => (S(1) * Math.Exp(-9 * t) + 0.4 * S(3.93) * Math.Exp(-24 * t)) * 0.95,
            Voice.Pluck => (S(1) + 0.5 * S(2) * Math.Exp(-5 * t) + 0.25 * S(3) * Math.Exp(-8 * t)) * Math.Exp(-4.5 * t) * 0.7,
            _ => (S(1) + 0.25 * S(2)) * Math.Sin(Math.PI * Math.Min(1, t / length)) * 0.7,
        };
    }

    /// <summary>One sound as a WAV file (16-bit, mono).</summary>
    public static byte[] Wav(string key)
    {
        var p = key == Step ? Short : All[key]; int bar = (int)(p.Bar * Rate), bars = key == Step ? 1 : Math.Max(1, (int)(Length / p.Bar)); var one = new double[bar];
        foreach (var (at, note, len, loud) in p.Notes)
        {
            double f = 440 * Math.Pow(2, (note - 69) / 12.0), ring = p.Voice is Voice.Beep or Voice.Soft ? len : Math.Max(len, 1.1); int from = (int)(at * Rate), n = (int)(ring * Rate);
            for (int i = 0; i < n; i++) { double t = i / (double)Rate, edge = Math.Min(1, Math.Min(i, n - i) / (0.004 * Rate)); one[(from + i) % bar] += Sound(p.Voice, f, t, ring) * loud * edge; } // what rings on goes round into the next bar
        }
        double top = one.Max(Math.Abs); var s = new MemoryStream(); using var w = new BinaryWriter(s); int bytes = bar * bars * 2; w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        for (int b = 0; b < bars; b++) foreach (var v in one) w.Write((short)(v / top * 29000)); w.Flush(); return s.ToArray();
    }
    /// <summary>Writes them all into a folder (when the app is packaged).</summary>
    public static int Make(string folder) { Directory.CreateDirectory(folder); foreach (var k in Keys.Append(Step)) File.WriteAllBytes(Path.Combine(folder, k + ".wav"), Wav(k)); return 0; }
}
