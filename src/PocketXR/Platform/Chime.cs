using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Threading.Tasks;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>Plays short notes (Tones) through the PC's usual sound output.</summary>
public static class Chime
{
    private static readonly object gate = new();

    /// <summary>[volume] is 0 (nothing is played) to 1.</summary>
    public static void Play(IReadOnlyList<(double Hz, double Seconds)> notes, double volume)
    {
        if (!(volume > 0)) return;
        // Off the main thread: opening the sound output can take a moment, and longer over Bluetooth.
        Task.Run(() =>
        {
            try
            {
                lock (gate)
                {
                    using var player = new SoundPlayer(new MemoryStream(Tones.Wav(notes, volume)));
                    player.PlaySync();
                }
            }
            catch (Exception e)
            {
                Log.P($"sound: could not be played: {e.Message}");
            }
        });
    }
}
