using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// The calibration's sounds, for someone whose only screen is on the table (asked by Pierre Zammit, 31 December 2026):
/// a tick for each of the last three seconds, two rising notes when it worked, one low note when it did not. Pocket XR
/// for the Steam Deck is to have the same.
/// </summary>
public static class Tones
{
    public static readonly (double Hz, double Seconds)[] Tick = { (880, 0.06) };
    public static readonly (double Hz, double Seconds)[] Worked = { (660, 0.15), (990, 0.15) };
    public static readonly (double Hz, double Seconds)[] Failed = { (220, 0.4) };

    public const int Rate = 44100;

    /// <summary>How long to lie down for, still to go, as a whole number from [seconds] at the start; 0 when it is over.</summary>
    public static int SecondsLeft(double from, double now) => Math.Max(0, (int)Math.Ceiling(from - now));

    /// <summary>The notes, one after another, as a WAV file: 16 bit, one channel, each eased in and out so it does not click.</summary>
    public static byte[] Wav(IReadOnlyList<(double Hz, double Seconds)> notes, double level = 0.3)
    {
        var samples = new List<short>();
        foreach ((double hz, double seconds) in notes)
        {
            int n = (int)Math.Round(seconds * Rate);
            double ease = Math.Min(0.01 * Rate, n / 2.0);
            for (int i = 0; i < n; i++)
            {
                double edge = Math.Min(1, Math.Min(i, n - 1 - i) / ease);
                samples.Add((short)Math.Round(short.MaxValue * level * edge * Math.Sin(2 * Math.PI * hz * i / Rate)));
            }
        }
        int bytes = samples.Count * 2;
        using var m = new System.IO.MemoryStream();
        using var w = new System.IO.BinaryWriter(m);
        void Tag(string t) { foreach (char c in t) w.Write((byte)c); }
        Tag("RIFF"); w.Write(36 + bytes); Tag("WAVE");
        Tag("fmt "); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        Tag("data"); w.Write(bytes);
        foreach (short s in samples) w.Write(s);
        w.Flush();
        return m.ToArray();
    }
}
