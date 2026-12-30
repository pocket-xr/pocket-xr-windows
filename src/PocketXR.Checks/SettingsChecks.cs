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
    }
}
