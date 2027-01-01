using System.Linq;
using System.Text;
using PocketXR.Core;

namespace PocketXR.Checks;

public static class SettingsChecks
{
    public static void Run()
    {
        // An older file with only some keys takes the defaults for the rest.
        byte[] old = Encoding.UTF8.GetBytes("{\"screens\": 3, \"widthDeg\": 55}");
        SpaceSettings? s = SpaceSettings.TryDecode(old);
        Check.That(s?.Screens == 3, "screens read");
        Check.That(s?.WidthDeg == 55, "width read");
        Check.That(s?.Distance == 1.4, "distance defaults");
        Check.That(s?.TrackingMode == TrackingMode.BodyAnchor, "tracking mode defaults");

        var wild = new SpaceSettings();
        wild.Screens = 9;
        wild.Curve = -1;
        wild.IpdMm = 10;
        SpaceSettings c = wild.Clamped;
        Check.That(c.Screens == 6 && c.Curve == 0 && c.IpdMm == 54, "values brought inside their ranges");

        SpaceSettings? back = SpaceSettings.TryDecode(new SpaceSettings().Encode());
        Check.That(back == new SpaceSettings(), "a round trip keeps every value");

        // Steady mode's screen gap and whether Steady mode was on: defaults, ranges and a round trip.
        Check.That(s?.SteadyGapDeg == 0.6 && s?.SteadyOn == false, "steady gap and steady on default for an older file");
        var steady = new SpaceSettings { SteadyGapDeg = 1.7, SteadyOn = true };
        SpaceSettings? steadyBack = SpaceSettings.TryDecode(steady.Encode());
        Check.That(steadyBack?.SteadyGapDeg == 1.7 && steadyBack?.SteadyOn == true, "steady gap and steady on kept in a round trip");
        Check.That(new SpaceSettings { SteadyGapDeg = -2 }.Clamped.SteadyGapDeg == 0, "steady gap held at 0 or more");
        Check.That(new SpaceSettings { SteadyGapDeg = 9 }.Clamped.SteadyGapDeg == 3, "steady gap held at 3 degrees or less");
        Check.That(steady != new SpaceSettings(), "steady gap and steady on count in equality");

        // Edge fade, a slider since 0.4.37: the old words still read, an older version still reads ours.
        SpaceSettings? Fade(string json) => SpaceSettings.TryDecode(Encoding.UTF8.GetBytes(json));
        Check.That(Fade("{\"edgeFade\": \"off\"}")?.EdgeFadeAmount == 0 && Fade("{\"edgeFade\": \"soft\"}")?.EdgeFadeAmount == 0.7
            && Fade("{\"edgeFade\": \"wide\"}")?.EdgeFadeAmount == 1 && s?.EdgeFadeAmount == 0.7, "edge fade: the old words, and none, become amounts");
        Check.That(Fade("{\"edgeFade\": \"soft\", \"edgeFadeAmount\": 0.25}")?.EdgeFadeAmount == 0.25, "edge fade: the amount wins over the word");
        var faint = new SpaceSettings { EdgeFadeAmount = 0.15 };
        Check.That(SpaceSettings.TryDecode(faint.Encode())?.EdgeFadeAmount == 0.15 && faint != new SpaceSettings(), "edge fade: kept in a round trip, and counts in equality");
        Check.That(Encoding.UTF8.GetString(faint.Encode()).Contains("\"soft\""), "edge fade: the nearest word is saved too");
        Check.That(new SpaceSettings { EdgeFadeAmount = 3 }.Clamped.EdgeFadeAmount == 1 && new SpaceSettings { EdgeFadeAmount = -1 }.Clamped.EdgeFadeAmount == 0, "edge fade: held to 0 to 1");
        Check.That(EdgeFadeLook.Widths(0) == (0, 0, 0) && EdgeFadeLook.Widths(1) == (192, 96, 96), "edge fade: off, and as wide as Wide was");
        var old70 = EdgeFadeLook.Widths(0.7);
        Check.That(System.Math.Abs(old70.Outer - 96) < 0.5 && System.Math.Abs(old70.Inner - 48) < 0.5 && System.Math.Abs(old70.Vertical - 48) < 0.5, "edge fade: 70% looks as Soft did");
        Check.That(EdgeFadeLook.Widths(0.05).Outer is > 4 and < 5 && EdgeFadeLook.Widths(0.4).Outer < 96 / 2.0, "edge fade: the low end is thin and fine");

        // The dead zone, a slider since 0.4.39 in place of the Still lock switch, saved beside it.
        Check.That(new SpaceSettings().DeadZone == 1 && Fade("{\"stillLock\": false}")?.DeadZone == 0 && Fade("{\"stillLock\": true}")?.DeadZone == 1, "dead zone: the old switch becomes 0 or 100");
        Check.That(Fade("{\"stillLock\": true, \"deadZone\": 0.35}")?.DeadZone == 0.35, "dead zone: the amount wins over the switch");
        var third = new SpaceSettings { DeadZone = 0.35 };
        Check.That(SpaceSettings.TryDecode(third.Encode())?.DeadZone == 0.35 && third != new SpaceSettings(), "dead zone: kept in a round trip, and counts in equality");
        Check.That(Encoding.UTF8.GetString(third.Encode()).Contains("\"stillLock\": true") || Encoding.UTF8.GetString(third.Encode()).Contains("\"stillLock\":true"), "dead zone: an older version still finds its switch");
        Check.That(new SpaceSettings { DeadZone = 7 }.Clamped.DeadZone == 1 && new SpaceSettings { DeadZone = -1 }.Clamped.DeadZone == 0, "dead zone: held to 0 to 100");
        var drags = new SpaceSettings { HandScroll = false };
        Check.That(new SpaceSettings().HandScroll && SpaceSettings.TryDecode(drags.Encode())?.HandScroll == false && drags != new SpaceSettings(), "scroll by pinching: on at first, kept, and counts in equality");

        var louder = new SpaceSettings { SoundVolume = 0.35, HandScrollWithHand = true };
        SpaceSettings? read = SpaceSettings.TryDecode(louder.Encode());
        Check.That(read?.SoundVolume == 0.35 && read.HandScrollWithHand && louder != new SpaceSettings { HandScrollWithHand = true } && louder != new SpaceSettings { SoundVolume = 0.35 }, "sound volume and the way a hand scrolls: kept, and count in equality");
        Check.That(new SpaceSettings { SoundVolume = 4 }.Clamped.SoundVolume == 1 && Fade("{}")?.SoundVolume == 0.8 && Fade("{}")?.HandScrollWithHand == false, "sound volume: held to 0 to 100%, and 80% at first");

        SearchChecks();
        ToneChecks();
    }

    private static void SearchChecks()
    {
        SettingsEntry[] all =
        {
            new("Calibration", "Hands", "", Heading: true), new("Calibrate the glasses", "Drift", "Press Calibrate, take the glasses off. Calibrate"),
            new("Drift trim", "Drift", "For screens that still creep slowly sideways"), new("Dead zone", "Advanced", "Holds the screens still. At 100 it is the Still lock of earlier versions."),
            new("Recentre", "Size and shape", "Brings the screens in front"), new("Calibrate hand aim", "Calibration", "Five dots"),
            new("Edge fade", "Look", "To black at the edges"), new("Glow colour", "Look", "Blue"),
            new("Display delay", "Advanced", "How far ahead"), new("Screens", "Screens", "How many floating screens"),
        };
        string Best(string typed) => SettingsSearch.Find(all, typed) is { Count: > 0 } f ? all[f[0]].Title : "";
        Check.That(Best("calib") == "Calibrate the glasses", $"search: a few letters find Calibrate, before a card's name ({Best("calib")})");
        Check.That(SettingsSearch.Find(all, "calibrate").Take(2).All(i => all[i].Title.StartsWith("Calibrate")), "search: names come before words under them");
        Check.That(Best("calibrate drift") == "Calibrate the glasses", "search: every word counts, the card's name too");
        Check.That(Best("recenter") == "Recentre" && Best("Recent") == "Recentre" && Best("color") == "Glow colour", "search: American spelling finds ours");
        Check.That(Best("still lock") == "Dead zone" && Best("deadzone") == "Dead zone" && Best("DEAD") == "Dead zone", "search: the old name finds the dead zone");
        Check.That(Best("calbrate").StartsWith("Calibrate") && Best("calirbate").StartsWith("Calibrate") && Best("dispaly") == "Display delay", "search: one slip of a finger is forgiven");
        Check.That(SettingsSearch.Find(all, "").Count == 0 && SettingsSearch.Find(all, "  ,").Count == 0 && SettingsSearch.Find(all, "zebra").Count == 0, "search: nothing typed, or nothing like it, finds nothing");
        Check.That(SettingsSearch.Find(all, "drift zebra").Count == 0, "search: one word that is nowhere finds nothing");
    }

    private static void ToneChecks()
    {
        byte[] wav = Tones.Wav(Tones.Worked, 1);
        int samples = 2 * (int)System.Math.Round(0.15 * Tones.Rate);
        Check.That(wav.Length == 44 + samples * 2 && Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && Encoding.ASCII.GetString(wav, 8, 8) == "WAVEfmt " && System.BitConverter.ToInt32(wav, 40) == samples * 2, "sounds: a whole WAV file");
        short At(int i) => System.BitConverter.ToInt16(wav, 44 + i * 2);
        int loudest = 0;
        for (int i = 0; i < samples; i++) loudest = System.Math.Max(loudest, System.Math.Abs((int)At(i)));
        Check.That(At(0) == 0 && At(samples - 1) == 0 && loudest is > 30500 and < 31200, $"sounds: they start and end in silence, and full volume is nearly all there is ({loudest})");
        int Loudest(double volume) { byte[] w = Tones.Wav(Tones.Failed, volume); int m = 0; for (int i = 44; i < w.Length; i += 2) m = System.Math.Max(m, System.Math.Abs((int)System.BitConverter.ToInt16(w, i))); return m; }
        Check.That(Loudest(0) == 0 && Loudest(0.5) is > 7500 and < 8000 && Loudest(0.8) > 19000, "sounds: the volume goes from silent to loud, and starts twice as loud as 0.4.39");
        Check.That(Tones.SecondsLeft(8, 0) == 8 && Tones.SecondsLeft(8, 0.25) == 8 && Tones.SecondsLeft(8, 5.01) == 3 && Tones.SecondsLeft(8, 7.9) == 1 && Tones.SecondsLeft(8, 8) == 0 && Tones.SecondsLeft(8, 9) == 0, "sounds: the countdown goes 8 to 1");
    }
}
