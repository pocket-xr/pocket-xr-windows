using System;
using PocketXR.Core;

namespace PocketXR.Checks;

/// <summary>"Use only the glasses (turn off this PC's screen)" and the guard against display changes that never end
/// (a tester's GPD Pocket 4 with XREAL One Pro glasses, 0.4.21).</summary>
public static class PcScreenOffChecks
{
    public static void Run()
    {
        Rules();
        Records();
        PathsWithout();
        Guard();
        Setting();
    }

    private static void Rules()
    {
        var p = new PcScreenOff();
        Check.That(p.Next(settingOn: false, spaceShown: true, floating: 2, panelActive: true) == PcScreenOff.Step.None, "switch off: the PC's screen is left alone");
        Check.That(p.Next(true, false, 2, true) == PcScreenOff.Step.None, "the Space not drawn: left alone");
        Check.That(p.Next(true, true, 0, true) == PcScreenOff.Step.None, "no floating screens: never turned off (nothing would be left to see)");
        Check.That(p.Next(true, true, 2, false) == PcScreenOff.Step.None, "already off (Windows' own doing): nothing to do");
        Check.That(p.Next(true, true, 2, true) == PcScreenOff.Step.TurnOff, "switch on, Space drawn with floating screens, screen on: turned off");
        p.Done(PcScreenOff.Step.TurnOff, true);
        Check.That(p.Held, "held off once Windows took it");
        Check.That(p.Next(true, true, 2, false) == PcScreenOff.Step.None, "held, all as it was: nothing");
        Check.That(p.Next(true, false, 2, false) == PcScreenOff.Step.Restore, "held, the glasses' display gone: put back");
        p.Done(PcScreenOff.Step.Restore, true);
        Check.That(!p.Held, "put back: not held");

        p = Holding();
        Check.That(p.Next(false, true, 2, false) == PcScreenOff.Step.Restore, "held, switch turned off: put back");
        p = Holding();
        Check.That(p.Next(true, true, 0, false) == PcScreenOff.Step.Restore, "held, the floating screens gone: put back before anything else");

        // Someone turned it on again (Win+P): let go, and not turned off again until the Space stops and starts.
        p = Holding();
        Check.That(p.Next(true, true, 2, true) == PcScreenOff.Step.LetGo, "held, the screen came back on outside Pocket XR: let go");
        p.Done(PcScreenOff.Step.LetGo, true);
        Check.That(!p.Held && p.Yielded, "let go: not held, and yielded");
        Check.That(p.Next(true, true, 2, true) == PcScreenOff.Step.None, "after letting go: not turned off again while the Space runs (no fighting)");
        Check.That(p.Next(true, false, 2, true) == PcScreenOff.Step.None, "the Space stops");
        Check.That(p.Next(true, true, 2, true) == PcScreenOff.Step.TurnOff, "the Space starts again: turned off again");

        // Windows refused: not asked again until the Space stops, so a refusal cannot loop.
        p = new PcScreenOff();
        p.Done(PcScreenOff.Step.TurnOff, false);
        Check.That(!p.Held && p.Next(true, true, 2, true) == PcScreenOff.Step.None, "refused: not asked again while the Space runs");
        p.Next(false, true, 2, true);
        Check.That(p.Next(true, true, 2, true) == PcScreenOff.Step.TurnOff, "the switch turned off and on: asked again");
    }

    private static PcScreenOff Holding()
    {
        var p = new PcScreenOff();
        p.Next(true, true, 2, true);
        p.Done(PcScreenOff.Step.TurnOff, true);
        return p;
    }

    private static void Records()
    {
        var (paths, modes) = Sample();
        var r = new PcScreenOff.Record(paths, 3, modes, 6, new[] { (0x1234_5678_9ABCL, 7u), (5L, 8u) }, "2026-12-08 10:00:00");
        PcScreenOff.Record? back = PcScreenOff.Parse(PcScreenOff.Format(r));
        Check.That(back != null && back.PathCount == 3 && back.ModeCount == 6 && back.Panels.Count == 2 && back.Panels[0] == r.Panels[0] && back.Panels[1] == r.Panels[1]
            && back.Paths.AsSpan().SequenceEqual(paths) && back.Modes.AsSpan().SequenceEqual(modes) && back.When == r.When, "the record reads back as written");
        Check.That(PcScreenOff.Parse(PcScreenOff.Format(r).Replace("\n", "\r\n")) != null, "the record reads with Windows line ends");
        Check.That(PcScreenOff.Parse("") == null, "an empty file is no record");
        Check.That(PcScreenOff.Parse("something else\npanel 1 2\n") == null, "another file is no record");
        Check.That(PcScreenOff.Parse(PcScreenOff.Format(r).Replace("paths 3", "paths 4")) == null, "a count that does not match the bytes: refused");
        Check.That(PcScreenOff.Parse(PcScreenOff.Format(r).Replace("panel ", "panel x")) == null, "a damaged number: refused");
        Check.That(PcScreenOff.Parse(PcScreenOff.Format(r).Split('\n')[0] + "\n") == null, "a record cut short: refused");
    }

    private static void PathsWithout()
    {
        Check.That(PcScreenOff.IsBuiltIn(0x80000000) && PcScreenOff.IsBuiltIn(11) && PcScreenOff.IsBuiltIn(6) && PcScreenOff.IsBuiltIn(13),
            "internal, embedded DisplayPort, LVDS and embedded UDI are built-in screens");
        Check.That(!PcScreenOff.IsBuiltIn(10) && !PcScreenOff.IsBuiltIn(5) && !PcScreenOff.IsBuiltIn(0xFFFFFFFF), "DisplayPort, HDMI and other outputs are not");

        var (paths, modes) = Sample();
        // Path 0 the PC's screen at 0,0 (main), path 1 the glasses at -1920,0, path 2 a floating screen at 2560,0.
        var without = PcScreenOff.Without(paths, 3, modes, 6, drop: new[] { 0 }, mainAt: 2);
        Check.That(without != null, "two displays left: allowed");
        if (without is not var (p, pc, m, mc)) return;
        Check.That(pc == 2 && mc == 4, "the PC's screen's path and its two modes taken out");
        Check.That(BitConverter.ToUInt32(p, 28) == 101 && BitConverter.ToUInt32(p, 72 + 28) == 102, "the glasses and the floating screen kept, in order");
        uint s0 = BitConverter.ToUInt32(p, 12), t0 = BitConverter.ToUInt32(p, 32), s1 = BitConverter.ToUInt32(p, 72 + 12), t1 = BitConverter.ToUInt32(p, 72 + 32);
        Check.That(s0 < mc && t0 < mc && s1 < mc && t1 < mc && new[] { s0, t0, s1, t1 }.Length == 4 && s0 != t0 && s1 != t1 && s0 != s1, "mode numbers renumbered within the modes kept");
        Check.That(BitConverter.ToUInt32(m, (int)s0 * 64 + 4) == 1 && BitConverter.ToUInt32(m, (int)s1 * 64 + 4) == 2, "each path still points at its own source mode");
        Check.That(X(m, s1) == 0 && Y(m, s1) == 0, "the chosen floating screen is at 0,0: Windows' main display");
        Check.That(X(m, s0) == -1920 - 2560 && Y(m, s0) == 0, "the glasses' display moved with it, the same distance apart");

        var noMain = PcScreenOff.Without(paths, 3, modes, 6, drop: new[] { 0 }, mainAt: -1);
        Check.That(noMain is var (_, _, nm, nmc) && nmc == 4 && FirstSourceAtOrigin(nm, nmc), "no main given: a display left is put at 0,0");
        Check.That(PcScreenOff.Without(paths, 1, modes, 2, drop: new[] { 0 }, mainAt: -1) == null, "the PC's screen the only one on: never turned off");
        Check.That(PcScreenOff.Without(paths, 3, modes, 6, drop: new[] { 5 }, mainAt: -1) == null, "no such path: nothing");
        Check.That(PcScreenOff.Without(paths, 3, modes, 6, drop: Array.Empty<int>(), mainAt: -1) == null, "nothing to drop: nothing");
        Check.That(PcScreenOff.Without(paths, 3, modes, 6, drop: new[] { 0, 1, 2 }, mainAt: -1) == null, "every display: never");
        // A laptop's screen and a monitor both off (here the glasses' path stands in for the monitor's): one left, at 0,0.
        var two = PcScreenOff.Without(paths, 3, modes, 6, drop: new[] { 0, 1 }, mainAt: 2);
        Check.That(two is var (tp, tpc, tm, tmc) && tpc == 1 && tmc == 2 && BitConverter.ToUInt32(tp, 28) == 102 && FirstSourceAtOrigin(tm, tmc),
            "two screens dropped together: the floating screen is left, as the main display");

        // Which displays are the PC's own. Pierre's laptop, 30 Dec 2026: a Philips monitor on HDMI (5) or DisplayPort (10).
        Check.That(PcScreenOff.IsPcScreen(5, true, false, false) && PcScreenOff.IsPcScreen(10, true, false, false), "a monitor is the PC's own screen");
        Check.That(PcScreenOff.IsPcScreen(11, true, false, false) && PcScreenOff.IsPcScreen(0x80000000, false, false, false), "a built-in screen is, named or not");
        Check.That(!PcScreenOff.IsPcScreen(10, true, true, false), "the glasses never are");
        Check.That(!PcScreenOff.IsPcScreen(0xFFFFFFFF, true, false, true) && !PcScreenOff.IsPcScreen(17, true, false, false), "a virtual display never is");
        Check.That(!PcScreenOff.IsPcScreen(10, false, false, false), "an unknown display is left on: it could be the glasses");
    }

    private static void Guard()
    {
        var g = new DisplayChangeGuard();
        bool all = true;
        for (int i = 0; i < DisplayChangeGuard.Limit; i++) all &= g.May(100 + i);
        Check.That(all, "a few changes close together are allowed");
        Check.That(!g.May(100 + DisplayChangeGuard.Limit) && g.JustPaused, "one more within the window: stopped, said once");
        Check.That(!g.May(120) && !g.JustPaused && g.Paused(120), "stopped for a while, not said again");
        Check.That(g.May(100 + DisplayChangeGuard.Limit + DisplayChangeGuard.PauseS + 1), "allowed again after the pause");

        var spaced = new DisplayChangeGuard();
        bool ok = true;
        for (int i = 0; i < 50; i++) ok &= spaced.May(i * (DisplayChangeGuard.WindowS / DisplayChangeGuard.Limit + 0.5));
        Check.That(ok, "changes spread out (a person dragging screens about now and then) are never stopped");
    }

    private static void Setting()
    {
        Check.That(!new SpaceSettings().GlassesOnlyPcOff, "Use only the glasses is off unless turned on");
        var s = new SpaceSettings { GlassesOnlyPcOff = true };
        SpaceSettings? back = SpaceSettings.TryDecode(s.Encode());
        Check.That(back != null && back.GlassesOnlyPcOff && back == s, "Use only the glasses is saved and read back");
        var moved = new SpaceSettings { GlassesOnlyPcOff = true };
        moved.MoveScreen(0, 1, 0); // copies every setting through its clamped self
        Check.That(moved.GlassesOnlyPcOff && new SpaceSettings() != s, "kept when settings are copied, and counted when they are compared");
    }

    /// <summary>Three active paths and their six modes (source then target for each), as QueryDisplayConfig lays them
    /// out: the PC's screen (embedded DisplayPort) at 0,0, the glasses at -1920,0, a floating screen at 2560,0.</summary>
    private static (byte[] Paths, byte[] Modes) Sample()
    {
        var paths = new byte[3 * 72];
        var modes = new byte[6 * 64];
        (uint Target, uint Tech, int X, int Y)[] d = { (100, 11, 0, 0), (101, 10, -1920, 0), (102, 0xFFFFFFFF, 2560, 0) };
        for (int i = 0; i < 3; i++)
        {
            int at = i * 72;
            BitConverter.TryWriteBytes(paths.AsSpan(at + 8, 4), (uint)i);           // source id
            BitConverter.TryWriteBytes(paths.AsSpan(at + 12, 4), (uint)(2 * i));     // source mode
            BitConverter.TryWriteBytes(paths.AsSpan(at + 28, 4), d[i].Target);       // target id
            BitConverter.TryWriteBytes(paths.AsSpan(at + 32, 4), (uint)(2 * i + 1)); // target mode
            BitConverter.TryWriteBytes(paths.AsSpan(at + 36, 4), d[i].Tech);
            BitConverter.TryWriteBytes(paths.AsSpan(at + 68, 4), 1u);                // active
            int src = 2 * i * 64, tgt = (2 * i + 1) * 64;
            BitConverter.TryWriteBytes(modes.AsSpan(src, 4), 1u);                    // source mode
            BitConverter.TryWriteBytes(modes.AsSpan(src + 4, 4), (uint)i);
            BitConverter.TryWriteBytes(modes.AsSpan(src + 16, 4), 1920u);
            BitConverter.TryWriteBytes(modes.AsSpan(src + 20, 4), 1080u);
            BitConverter.TryWriteBytes(modes.AsSpan(src + 28, 4), d[i].X);
            BitConverter.TryWriteBytes(modes.AsSpan(src + 32, 4), d[i].Y);
            BitConverter.TryWriteBytes(modes.AsSpan(tgt, 4), 2u);                    // target mode
            BitConverter.TryWriteBytes(modes.AsSpan(tgt + 4, 4), d[i].Target);
        }
        return (paths, modes);
    }

    private static int X(byte[] modes, uint m) => BitConverter.ToInt32(modes, (int)m * 64 + 28);
    private static int Y(byte[] modes, uint m) => BitConverter.ToInt32(modes, (int)m * 64 + 32);

    private static bool FirstSourceAtOrigin(byte[] modes, uint count)
    {
        for (uint m = 0; m < count; m++)
            if (BitConverter.ToUInt32(modes, (int)m * 64) == 1) return X(modes, m) == 0 && Y(modes, m) == 0;
        return false;
    }
}
