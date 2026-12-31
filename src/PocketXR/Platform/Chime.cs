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

    public static void Play(IReadOnlyList<(double Hz, double Seconds)> notes)
    {
        // Off the main thread: opening the sound output can take a moment, and longer over Bluetooth.
        Task.Run(() =>
        {
            try
            {
                lock (gate)
                {
                    using var player = new SoundPlayer(new MemoryStream(Tones.Wav(notes)));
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
