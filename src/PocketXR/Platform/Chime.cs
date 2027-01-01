using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>
/// Plays short notes (Tones), through the output Windows uses or every output that is on. Up to 0.4.40 Windows' own
/// simple player did it, which says nothing when nothing is heard, and opened the output anew for each note: one that
/// sleeps (a display's, Bluetooth) may lose the start of a sound while it wakes. Here it is opened first and kept awake
/// through a calibration, and the log says which outputs played, how loud Windows has them and that the sound reached them.
/// </summary>
public static class Chime
{
    /// <summary>How long an output is given to wake before its first note, and how long it is kept after the last.</summary>
    private const double WakeS = 0.5, LingerS = 2;
    private static readonly object gate = new();
    private static readonly List<Out> open = new();
    private static Task line = Task.CompletedTask;
    private static bool openEverywhere;
    private static double keepUntil;
    private static Timer? closer;

    private static double Now => Environment.TickCount64 / 1000.0;

    /// <summary>What became of the last sound, for the settings; null before the first.</summary>
    public static string? Heard { get; private set; }

    /// <summary>A sound has been played, on a thread of its own.</summary>
    public static event Action? Played;

    /// <summary>Opens the outputs for sounds to come within [seconds].</summary>
    public static void Open(double volume, bool everywhere, double seconds)
    {
        if (volume > 0) Next(() => Ready(everywhere, seconds));
    }

    /// <summary>No more sounds are coming: the outputs close once the last has played.</summary>
    public static void Close() => Next(() => Keep(LingerS, shorten: true));

    /// <summary>[volume] is 0 (nothing is played) to 1.</summary>
    public static void Play(IReadOnlyList<(double Hz, double Seconds)> notes, double volume, bool everywhere)
    {
        if (volume > 0) Next(() => PlayNow(notes, volume, everywhere));
    }

    /// <summary>Waits for the sounds asked for to be played (the command line test).</summary>
    public static void Finish()
    {
        Task t;
        lock (gate) t = line;
        t.Wait(TimeSpan.FromSeconds(15));
    }

    /// <summary>One after another and off the main thread: opening an output can take a moment, and longer over Bluetooth.</summary>
    private static void Next(Action what)
    {
        lock (gate)
        {
            line = line.ContinueWith(_ =>
            {
                try { what(); }
                catch (Exception e) { Log.P($"sound: {e.Message}"); }
            }, TaskScheduler.Default);
        }
    }

    private static void PlayNow(IReadOnlyList<(double Hz, double Seconds)> notes, double volume, bool everywhere)
    {
        Ready(everywhere, LingerS);
        if (open.Count == 0) return;
        short[] samples = Tones.Samples(notes, volume);
        foreach (Out o in open) o.Notes.Add(samples);
        double until = Now + notes.Sum(n => n.Seconds) + 0.25;
        foreach (Out o in open) o.Listen();
        while (Now < until)
        {
            foreach (Out o in open) o.Measure();
            Thread.Sleep(15);
        }
        Keep(LingerS, shorten: false);
        string words = string.Join("; ", open.Select(o => o.Words()));
        Heard = string.Join("\n", open.Select(o => o.Plain()));
        Played?.Invoke();
        Log.P($"sound: {(notes == Tones.Tick ? "tick" : notes == Tones.Worked ? "two notes" : "low note")} at {volume * 100:0}% on {words}");
    }

    private static void Ready(bool everywhere, double seconds)
    {
        Keep(seconds, shorten: false);
        if (open.Count > 0 && openEverywhere == everywhere && open.All(o => o.Running)) return;
        Shut();
        openEverywhere = everywhere;
        using var all = new MMDeviceEnumerator();
        var wanted = new List<MMDevice>();
        string? usual = null;
        try
        {
            MMDevice d = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            usual = d.ID;
            wanted.Add(d);
        }
        catch (Exception e)
        {
            Log.P($"sound: Windows has no output in use ({e.Message})");
        }
        if (everywhere)
        {
            foreach (MMDevice d in all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Where(d => d.ID != usual))
            {
                // A program's own output (a virtual cable, a streaming one) is heard by nobody here, and may be going into a call.
                if (Virtual(d)) d.Dispose();
                else wanted.Add(d);
            }
        }
        foreach (MMDevice d in wanted)
        {
            string name = "an output";
            try
            {
                name = d.FriendlyName;
                open.Add(new Out(d, name, d.ID == usual));
            }
            catch (Exception e)
            {
                Log.P($"sound: {name} could not be opened ({e.Message})");
            }
        }
        if (open.Count == 0)
        {
            Heard = "Windows has no sound output that could be opened.";
            return;
        }
        Thread.Sleep(TimeSpan.FromSeconds(WakeS));
    }

    /// <summary>Whether an output is made by a program and has no device behind it: Windows lists its driver under ROOT,
    /// and a real one's under the bus it is on (USB, HDAUDIO and so on).</summary>
    private static bool Virtual(MMDevice d)
    {
        try
        {
            var enumerator = new PropertyKey(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);
            return d.Properties.Contains(enumerator) && string.Equals(d.Properties[enumerator].Value as string, "ROOT", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void Keep(double seconds, bool shorten)
    {
        double until = Now + seconds;
        keepUntil = shorten ? until : Math.Max(keepUntil, until);
        closer ??= new Timer(_ => Next(() =>
        {
            if (open.Count > 0 && Now >= keepUntil) Shut();
        }), null, 1000, 1000);
    }

    private static void Shut()
    {
        foreach (Out o in open) o.Dispose();
        open.Clear();
        closer?.Dispose();
        closer = null;
    }

    /// <summary>One output, open and playing: the notes, and between them next to nothing.</summary>
    private sealed class Out : IDisposable
    {
        public readonly NoteSource Notes = new();
        /// <summary>The loudest Pocket XR itself has been on this output; null when Windows does not say.</summary>
        private float? peak;
        private AudioSessionControl? session;
        private readonly MMDevice device;
        private readonly WasapiOut player;
        private readonly string name;
        private readonly bool usual;
        private volatile bool stopped;

        public Out(MMDevice device, string name, bool usual)
        {
            this.device = device;
            this.name = name;
            this.usual = usual;
            player = new WasapiOut(device, AudioClientShareMode.Shared, true, 60);
            player.PlaybackStopped += (_, e) =>
            {
                stopped = true;
                if (e.Exception != null) Log.P($"sound: {name} stopped ({e.Exception.Message})");
            };
            player.Init(Notes);
            player.Play();
        }

        public bool Running => !stopped;

        /// <summary>Finds Pocket XR's own line in the output's mixer: the output's level is that of every program together.</summary>
        public void Listen()
        {
            peak = null;
            try
            {
                if (session == null)
                {
                    AudioSessionManager mixer = device.AudioSessionManager;
                    mixer.RefreshSessions();
                    for (int i = 0; i < mixer.Sessions.Count; i++)
                    {
                        AudioSessionControl s = mixer.Sessions[i];
                        if (s.GetProcessID == (uint)Environment.ProcessId && session == null) session = s;
                        else s.Dispose();
                    }
                }
                peak = session?.AudioMeterInformation.MasterPeakValue;
            }
            catch (Exception) { }
        }

        public void Measure()
        {
            if (peak is not float was || session == null) return;
            try { peak = Math.Max(was, session.AudioMeterInformation.MasterPeakValue); }
            catch (Exception) { }
        }

        /// <summary>Windows' volume for the output and for Pocket XR on it, and whether either is muted.</summary>
        private (double Volume, bool Muted, double Ours, bool OursMuted)? Levels()
        {
            try
            {
                SimpleAudioVolume ours = device.AudioSessionManager.SimpleAudioVolume;
                return (device.AudioEndpointVolume.MasterVolumeLevelScalar, device.AudioEndpointVolume.Mute, ours.Volume, ours.Mute);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public string Words()
        {
            string levels = Levels() is (double v, bool m, double o, bool om)
                ? $"Windows' volume {v * 100:0}%{(m ? " MUTED" : "")}, Pocket XR's in the mixer {o * 100:0}%{(om ? " MUTED" : "")}" : "volume unknown";
            return FormattableString.Invariant($"\"{name}\"{(usual ? " (the one in use)" : "")}: {levels}, its own level reached {(peak is float p ? p.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "unknown")}{(stopped ? ", stopped" : "")}");
        }

        public string Plain()
        {
            string how = Levels() is not (double v, bool m, double o, bool om) ? "played"
                : m ? "muted in Windows" : om ? "Pocket XR is muted in Windows' volume mixer"
                : stopped || peak < 0.0005 ? "nothing came through"
                : $"played, with Windows' volume at {v * 100:0}%{(o < 0.995 ? $" and Pocket XR's in the mixer at {o * 100:0}%" : "")}";
            return $"{name}: {how}.";
        }

        public void Dispose()
        {
            try { player.Stop(); } catch (Exception) { }
            player.Dispose();
            session?.Dispose();
            device.Dispose();
        }
    }

    /// <summary>The notes as they are added, in both channels. Between them the last bit flickers: far too quiet to hear,
    /// but an output that sleeps when it is given pure silence stays awake.</summary>
    private sealed class NoteSource : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(Tones.Rate, 16, 2);
        private readonly Queue<short[]> waiting = new();
        private short[]? now;
        private int at;
        private uint noise = 1;

        public void Add(short[] samples)
        {
            lock (waiting) waiting.Enqueue(samples);
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            lock (waiting)
            {
                for (int i = 0; i + 3 < count; i += 4)
                {
                    if (now == null || at >= now.Length)
                    {
                        now = waiting.Count > 0 ? waiting.Dequeue() : null;
                        at = 0;
                    }
                    noise = noise * 1664525 + 1013904223;
                    short s = now != null ? now[at++] : (short)((noise >> 24) % 3 - 1);
                    buffer[offset + i] = buffer[offset + i + 2] = (byte)s;
                    buffer[offset + i + 1] = buffer[offset + i + 3] = (byte)(s >> 8);
                }
            }
            return count;
        }
    }
}
