using System;
using System.Collections.Generic;
using System.IO;
using PocketXR.Core;
using Box = PocketXR.Core.StrayWindows.Box;

namespace PocketXR.Checks;

/// <summary>Pierre Zammit's list on 0.4.31 (30 Dec 2026, XBX A01+, a laptop with its screen off): windows left on the
/// glasses' own display, the height Recentre lost, and the drift.</summary>
public static class GlassesOnlyChecks
{
    private const double Rad = Math.PI / 180;

    public static void Run()
    {
        Windows();
        Height();
        Drift();
    }

    private static void Windows()
    {
        // As Pierre's log had them: Screen 1 main at 0,0 and the glasses' own display to its right.
        var glasses = new Box(1920, 0, 3840, 1080);
        var screen = new Box(0, 0, 1920, 1040); // less a taskbar
        Check.That(StrayWindows.IsOn(new Box(2000, 100, 3000, 800), glasses), "a window on the glasses' display is a stray");
        Check.That(!StrayWindows.IsOn(new Box(1000, 100, 2700, 800), glasses), "one with its middle on the floating screen is not");
        Check.That(StrayWindows.Move(new Box(2000, 100, 3000, 800), glasses, screen) == new Box(80, 100, 1080, 800), "it goes to the same place on the floating screen");
        Check.That(StrayWindows.Move(new Box(3000, 700, 3900, 1100), glasses, screen) == new Box(1020, 640, 1920, 1040), "one over the edge comes all the way in");
        Check.That(StrayWindows.Move(new Box(1900, -20, 4400, 1200), glasses, screen) == screen, "one too big is made to fit");
        var left = new Box(-1920, 0, 0, 1080);
        Check.That(StrayWindows.Move(new Box(-1820, 50, -820, 650), left, screen) == new Box(100, 50, 1100, 650), "and with the glasses' display on the left");

        Check.That(StrayWindows.Nearest(2500, 300, new[] { new Box(0, 0, 1920, 1080) }) == (1919, 300), "the pointer stops at the floating screen's edge");
        Check.That(StrayWindows.Nearest(2500, 1200, new[] { new Box(0, 0, 1920, 1080), new Box(0, 1080, 1920, 2160) }) == (1919, 1200), "the nearest of two screens");
        Check.That(StrayWindows.Nearest(5, 5, Array.Empty<Box>()) == null, "no screens: nowhere to go");

        var tries = new StrayTries();
        for (int i = 0; i < StrayTries.Limit; i++) Check.That(tries.ToMove(new long[] { 7 }).Count == 1, $"moved, time {i + 1}");
        Check.That(tries.ToMove(new long[] { 7, 8 }) is [8], "a window that keeps going back is left alone, another is not");
        tries.ToMove(Array.Empty<long>());
        Check.That(tries.ToMove(new long[] { 7 }).Count == 1, "once it has been away it is moved again");
    }

    private static void Height()
    {
        var s = new SpaceSettings();
        Check.That(!RecentreHeight.Kept(s, 0, 0), "nothing moved by hand: Recentre as before");
        s.OffsetYawDeg = 20;
        Check.That(!RecentreHeight.Kept(s, 0, 0), "moved sideways only: as before");
        s.OffsetPitchDeg = -18;
        Check.That(RecentreHeight.Kept(s, -15, -18), "screens put lower and looked at: the height stays");
        Check.That(RecentreHeight.Kept(s, 0, -18), "and with the head level");
        Check.That(!RecentreHeight.Kept(s, 40, -18), "a head far above them brings them back to it");
        var one = new SpaceSettings { ScreenPitchDeg = new List<double> { 0, -12 } };
        Check.That(RecentreHeight.Kept(one, -5, -6), "one screen moved down counts too");

        // The head 20 degrees down, the screens' height kept: the heading is taken, the pitch is not.
        var f = new HeadFusion(HeadFusion.Axes.Aura);
        var pose = new HeadPose(f);
        Feed(f, 3, pitchDeg: -20);
        Feed(f, 1, pitchDeg: -20, yawRateDeg: 30);
        pose.Recentre(0, followTilt: true, keepTilt: true);
        Feed(f, 0.1, pitchDeg: -20);
        (double yaw, double pitch) = HeadMath.YawPitchDeg(f.View());
        Check.That(Check.Near(yaw, 0, 0.5) && Check.Near(pitch, -20, 1), $"keeping the height changes only the heading ({yaw:0.0}, {pitch:0.0})");
        Check.That(f.RecentrePitchDeg == 0, "and the recentre's own pitch stays");
        pose.Recentre(0, followTilt: true);
        Feed(f, 0.1, pitchDeg: -20);
        Check.That(Check.Near(f.RecentrePitchDeg, -20, 1), "a recentre that does not keep it takes the head's pitch");

        // Pierre on 0.4.33: a double tap in a new position brings the screens there, up and down too; and with the head
        // on low screens it leaves them low (his first report).
        foreach (double at in new[] { -4.0, -20.0, 8.0 })
        {
            var head = new HeadFusion(HeadFusion.Axes.Aura);
            Feed(head, 3, pitchDeg: at);
            new HeadPose(head).Recentre(0, followTilt: true);
            Feed(head, 0.1, pitchDeg: at);
            double off = HeadMath.YawPitchDeg(head.View()).Pitch;
            Check.That(Check.Near(off, 0, 0.5) && Check.Near(head.RecentrePitchDeg, at, 0.5), $"a head at {at:0} deg has the screens in front of it ({off:0.0}, {head.RecentrePitchDeg:0.0})");
        }

        // One screen moved 12 degrees down by hand: its middle comes to the head, not the place it was moved from.
        var single = new SpaceSettings { Screens = 1, ScreenPitchDeg = new List<double> { -12 }, OffsetPitchDeg = -3 };
        PanelPlacement[] placed = SpaceLayout.Arrange(ArrangeLayout.Row, new[] { 16.0 / 9 }, 40, 1.4, 0);
        Check.That(Check.Near(RecentreHeight.MiddleMovedDeg(placed, new SpaceSettings()), 0, 1e-9), "nothing moved by hand: no shift");
        placed[0].PitchDeg += -12 - 3;
        double moved = RecentreHeight.MiddleMovedDeg(placed, single);
        Check.That(Check.Near(moved, -12, 1e-9), $"the screen's own move counts, the whole Space's does not ({moved:0.0})");
        Feed(f, 3, pitchDeg: -20);
        pose.Recentre(0, followTilt: true, middlePitchDeg: moved);
        Feed(f, 0.1, pitchDeg: -20);
        Check.That(Check.Near(HeadMath.YawPitchDeg(f.View()).Pitch, -12, 0.5), "so the head looks at the moved screen's middle");
    }

    private static ulong clock = 1;

    /// <summary>[seconds] of reports at 1 kHz: the gyro reads [zero] (deg/s) with a turn on top and [noiseDeg] of noise.</summary>
    private static void Feed(HeadFusion f, double seconds, double pitchDeg = 0, double yawRateDeg = 0, Vec3? zero = null, double noiseDeg = 0)
    {
        var random = new Random(5);
        double p = pitchDeg * Rad;
        var accel = new Vec3(0, 9.81 * Math.Cos(p), -9.81 * Math.Sin(p));
        // A turn about the world's up axis, in head axes.
        Vec3 turn = accel * (yawRateDeg * Rad / 9.81);
        double N() => (random.NextDouble() - 0.5) * Math.Sqrt(12) * noiseDeg * Rad;
        for (int i = 0; i < (int)(seconds * 1000); i++)
        {
            clock += 1_000_000;
            var gyro = turn + (zero ?? Vec3.Zero) * Rad + new Vec3(N(), N(), N());
            f.Report(new ImuSample(timestampNs: clock, gyro: gyro, accel: accel), arrived: clock / 1e9);
        }
    }

    private static double Yaw(HeadFusion f) => HeadMath.YawPitchDeg(f.View()).Yaw;

    private static void Drift()
    {
        var zero = new Vec3(0.01, 0.04, -0.02); // deg/s, about what the same glasses show on the Steam Deck
        var f = new HeadFusion(HeadFusion.Axes.Aura, airFamily: true);
        Feed(f, 0.5, zero: zero, noiseDeg: 0.05);
        Check.That(!f.Calibrated && f.TakeCalibration() == null, "not calibrated at first");
        f.StartCalibration();
        Feed(f, 2, zero: zero, noiseDeg: 0.05);
        Check.That(f.TakeCalibration() == null, "no result while it runs");
        Feed(f, 2.1, zero: zero, noiseDeg: 0.05);
        GyroCalibration? done = f.TakeCalibration();
        Check.That(done is { Ok: true } && f.Calibrated && f.BiasReady, "four still seconds are taken");
        Check.That(Check.Near(f.GyroZero.Y / Rad, 0.04, 0.005), $"the zero is what the gyro read ({f.GyroZero.Y / Rad:0.000})");
        Check.That(f.TakeCalibration() == null, "the result is given once");

        // A worn head's sway does not move a calibrated zero; it did move a learnt one.
        Feed(f, 20, zero: new Vec3(0.01, 0.6, 0), noiseDeg: 0.4);
        Check.That(Check.Near(f.GyroZero.Y / Rad, 0.04, 0.01), "a worn head does not change it");
        var learnt = new HeadFusion(HeadFusion.Axes.Aura);
        Feed(learnt, 20, zero: new Vec3(0.01, 0.6, 0), noiseDeg: 0.4);
        Check.That(learnt.GyroZero.Y / Rad > 0.4, "which the learning without a calibration does");

        Vec3 before = f.GyroZero;
        f.StartCalibration();
        Feed(f, 4.1, zero: zero, noiseDeg: 0.5);
        Check.That(f.TakeCalibration() is { Ok: false } && f.GyroZero == before, "glasses that moved are not taken, and the zero stays");

        // Saved and read back, by model.
        string path = Path.Combine(Path.GetTempPath(), $"pxr-zero-{Guid.NewGuid():N}.json");
        try
        {
            string key = GyroZeroFile.Key(0x3318, 0x0442);
            Check.That(key == "3318:0442" && GyroZeroFile.Load(key, path) == null, "no file: no zero");
            Check.That(GyroZeroFile.Save(key, before, path) && GyroZeroFile.Save("3318:0424", Vec3.Zero, path), "saved");
            Check.That(GyroZeroFile.Load(key, path) == before, "read back as it was, beside another model's");
            var again = new HeadFusion(HeadFusion.Axes.Aura, zero: GyroZeroFile.Load(key, path), airFamily: true);
            Check.That(again.Calibrated && again.BiasReady, "used from the start next time");
            Feed(again, 60, zero: zero);
            Check.That(Math.Abs(Yaw(again)) < 0.3, $"and a still minute does not drift ({Yaw(again):0.00} deg)");
            File.WriteAllText(path, "{\"3318:0442\":[1,2]}");
            Check.That(GyroZeroFile.Load(key, path) == null, "a broken entry is no zero");
            File.WriteAllText(path, "nonsense");
            Check.That(GyroZeroFile.Load(key, path) == null, "nor is a broken file");
        }
        finally
        {
            File.Delete(path);
        }

        // The trim: 2 degrees a minute left turns the head's reading 2 degrees right in a minute.
        var t = new HeadFusion(HeadFusion.Axes.Aura, zero: Vec3.Zero);
        Feed(t, 0.1);
        t.SetTrim(2);
        Feed(t, 60);
        Check.That(Check.Near(Yaw(t), -2, 0.05), $"a trim of 2 degrees a minute to the left ({Yaw(t):0.00})");
        t.SetTrim(0);
        double at = Yaw(t);
        Feed(t, 10);
        Check.That(Check.Near(Yaw(t), at, 0.01), "and 0 stops it");

        var s = new SpaceSettings { DriftTrimDegMin = -1.5 };
        Check.That(SpaceSettings.Decode(s.Encode()).DriftTrimDegMin == -1.5, "the trim is saved");
        Check.That(new SpaceSettings { DriftTrimDegMin = 50 }.Clamped.DriftTrimDegMin == 6 && s != new SpaceSettings(), "held to 6 degrees a minute, and it counts as a change");
    }
}
