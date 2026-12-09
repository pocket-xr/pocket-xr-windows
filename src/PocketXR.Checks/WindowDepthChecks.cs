using System;
using System.Collections.Generic;
using System.Linq;
using PocketXR.Core;

namespace PocketXR.Checks;

/// <summary>
/// Depth between windows: which window is at which level, how far back a level is, and the settings. Made for Windows
/// first (the Mac has no WindowDepthChecks.swift yet).
/// </summary>
public static class WindowDepthChecks
{
    public static void Run()
    {
        // One 1920 x 1080 screen at the desktop's origin, and a second to its right.
        const double W = 1920, H = 1080;
        static DeskWindow Win(long id, double x, double y, double w, double h, long? group = null, bool top = false) =>
            new(id, group ?? id, x, y, w, h, top);
        static List<WindowLayer> On(params DeskWindow[] windows) => WindowDepth.Layers(windows, 0, 0, W, H);

        Check.That(On().Count == 0, "no windows, no layers");
        Check.That(WindowDepth.DesktopLevel(On()) == 1, "the desktop alone is one level back");
        Check.That(WindowDepth.Layers(new[] { Win(1, 0, 0, 100, 100) }, 0, 0, 0, 0).Count == 0, "a screen with no size has no layers");

        // Two windows that overlap, front first.
        List<WindowLayer> two = On(Win(1, 192, 108, 960, 540), Win(2, 576, 270, 960, 540));
        Check.That(two.Count == 2 && two[0].Id == 1 && two[1].Id == 2, "windows kept in their order, front first");
        Check.That(two[0].Level == 0 && two[1].Level == 1, "the front window at the screen, the next one level back");
        Check.That(WindowDepth.DesktopLevel(two) == 2, "the desktop one level behind the deepest window");
        Check.That(Check.Near(two[0].X0, 0.1) && Check.Near(two[0].Y0, 0.1) && Check.Near(two[0].X1, 0.6) && Check.Near(two[0].Y1, 0.6),
            "a window's edges as parts of the screen");

        // Hidden windows are left out: behind one window, or behind two that cover it between them.
        List<WindowLayer> behind = On(Win(1, 0, 0, 1000, 1000), Win(2, 100, 100, 300, 300), Win(3, 900, 0, 500, 500));
        Check.That(behind.Select(l => l.Id).SequenceEqual(new long[] { 1, 3 }), "a window wholly behind another is left out");
        Check.That(behind[1].Level == 1, "a hidden window takes no level");
        List<WindowLayer> shared = On(Win(1, 0, 0, 600, 1080), Win(2, 600, 0, 600, 1080), Win(3, 200, 200, 800, 400), Win(4, 1000, 0, 500, 500));
        Check.That(shared.Select(l => l.Id).SequenceEqual(new long[] { 1, 2, 4 }), "a window behind two that cover it between them is left out");
        List<WindowLayer> peeking = On(Win(1, 0, 0, 600, 1080), Win(2, 600, 0, 600, 1080), Win(3, 200, 200, 1100, 400));
        Check.That(peeking.Count == 3 && peeking[2].Level == 2, "a window showing a part of itself is kept");
        Check.That(On(Win(1, 0, 0, 600, 600), Win(2, 0, 0, 606, 10)).Count == 1, "a corner too small to see is left out");

        // A dialog goes with the window that owns it; a window kept on top is at the front and takes no level.
        List<WindowLayer> owned = On(Win(1, 0, 0, 800, 600), Win(2, 700, 300, 400, 300, group: 3), Win(3, 500, 200, 1200, 800));
        Check.That(owned.Select(l => l.Level).SequenceEqual(new[] { 0, 1, 1 }), "a dialog shares its owner's level");
        List<WindowLayer> top = On(Win(9, 0, 1032, 1920, 48, top: true), Win(1, 0, 0, 800, 600), Win(2, 400, 300, 800, 600));
        Check.That(top.Select(l => l.Level).SequenceEqual(new[] { 0, 0, 1 }), "a window kept on top is at the front and takes no level");
        Check.That(WindowDepth.DesktopLevel(On(Win(9, 0, 1032, 1920, 48, top: true))) == 1, "the taskbar alone leaves the desktop one level back");

        // Cut to the screen: a window on another screen is not there, one across two gives each its part.
        var across = new[] { Win(1, 1500, 100, 1000, 500), Win(2, 2500, 0, 800, 800), Win(3, 100, 100, 500, 500) };
        List<WindowLayer> left = WindowDepth.Layers(across, 0, 0, W, H), right = WindowDepth.Layers(across, 1920, 0, W, H);
        Check.That(left.Select(l => l.Id).SequenceEqual(new long[] { 1, 3 }) && right.Select(l => l.Id).SequenceEqual(new long[] { 1, 2 }),
            "each screen has the windows that are on it");
        Check.That(Check.Near(left[0].X0, 1500 / W) && left[0].X1 == 1 && right[0].X0 == 0 && Check.Near(right[0].X1, 580 / W),
            "a window across two screens gives each its part");
        Check.That(left[1].Level == 1 && right[1].Level == 1, "levels are counted on each screen by itself");

        // No more levels than MaxLevels, no more layers than MaxLayers.
        var cascade = Enumerable.Range(0, 9).Select(i => Win(i + 1, 40.0 * i, 40.0 * i, 800, 600)).ToArray();
        List<WindowLayer> deep = On(cascade);
        Check.That(deep.Count == 9 && deep.Select(l => l.Level).SequenceEqual(new[] { 0, 1, 2, 3, 4, 5, 5, 5, 5 }), "windows past the last level share it");
        Check.That(WindowDepth.DesktopLevel(deep) == WindowDepth.MaxLevels, "the desktop no deeper than the most levels");
        var tiles = Enumerable.Range(0, 16).Select(i => Win(i + 1, 120.0 * i, 0, 120, 1080)).ToArray();
        Check.That(On(tiles).Count == WindowDepth.MaxLayers, "no more layers than the renderer takes");

        // How far back a level is: equal steps of 1 / distance, so equal shifts between the eyes at any distance.
        Check.That(WindowDepth.Scale(0, 1, 1.4) == 1 && WindowDepth.Scale(3, 0, 1.4) == 1, "level 0, or no depth, is the screen itself");
        double a = WindowDepth.Scale(1, 0.5, 1.4), b = WindowDepth.Scale(2, 0.5, 1.4), c = WindowDepth.Scale(3, 0.5, 1.4);
        Check.That(a > 1 && b > a && c > b, "each level further away than the one before");
        Check.That(Check.Near(1 / 1.4 - 1 / (1.4 * a), 0.025) && Check.Near(1 / (1.4 * a) - 1 / (1.4 * b), 0.025)
            && Check.Near(1 / (1.4 * b) - 1 / (1.4 * c), 0.025), "each level the same step of 1 / distance");
        Check.That(Check.Near(6 * WindowDepth.Scale(6, 1, 6), WindowDepth.Farthest), "nothing drawn further away than the farthest");
        Check.That(WindowDepth.Scale(1.5, 0.5, 1.4) > a && WindowDepth.Scale(1.5, 0.5, 1.4) < b, "a window between two levels is between their distances");
        double near = WindowDepth.ShiftRad(1, 1, 1.4, 0.063), far = WindowDepth.ShiftRad(1, 1, 3, 0.063);
        Check.That(Check.Near(near, 0.063 * 0.05, 1e-5) && Check.Near(far, near, 1e-5), "one level shifts the eyes' pictures the same at any distance");
        Check.That(Check.Near(near * 180 / Math.PI, 0.18, 0.005), "a level at the full amount is 0.18 degrees between the eyes");
        Check.That(WindowDepth.ShiftRad(0, 1, 1.4, 0.063) == 0, "the front window is not shifted");

        // A change of level is moved to, not jumped to.
        Check.That(WindowDepth.Settle(2, 2, 0.1) == 2 && WindowDepth.Settle(0, 2, 0) == 0, "settled stays, and no time moves nothing");
        double moved = WindowDepth.Settle(0, 2, 0.011);
        Check.That(moved > 0 && moved < 2 && WindowDepth.Settle(moved, 2, 0.011) > moved, "a level moves toward its new place");
        Check.That(WindowDepth.Settle(0, 2, 2) == 2, "and arrives");
        var levels = new WindowDepthLevels();
        (double[] first, double firstDesktop) = levels.Step(two, 0.011);
        Check.That(first.SequenceEqual(new[] { 0.0, 1.0 }) && firstDesktop == 2, "windows seen first start at their levels");
        // The second window brought to the front.
        List<WindowLayer> swapped = On(Win(2, 576, 270, 960, 540), Win(1, 192, 108, 960, 540));
        (double[] next, _) = levels.Step(swapped, 0.011);
        Check.That(next[0] > 0 && next[0] < 1 && next[1] > 0 && next[1] < 1, "windows that swap places pass each other");
        Check.That(Check.Near(next[0] + next[1], 1), "one comes forward as the other goes back");
        (double[] last, double lastDesktop) = levels.Step(swapped, 3);
        Check.That(last.SequenceEqual(new[] { 0.0, 1.0 }) && lastDesktop == 2, "and settle at their levels");
        (_, double emptied) = levels.Step(On(), 0.011);
        Check.That(emptied < 2 && emptied > 1, "the desktop comes forward when the windows go");
        (double[] again, _) = levels.Step(two, 0.011);
        Check.That(again.SequenceEqual(new[] { 0.0, 1.0 }), "a window that went and came back starts at its level");

        // The settings: off at first, kept in a round trip, the amount held in its range, and an older file opens.
        var s = new SpaceSettings();
        Check.That(!s.WindowDepth && s.WindowDepthAmount == WindowDepth.DefaultAmount, "depth between windows is off at first");
        var on = new SpaceSettings { WindowDepth = true, WindowDepthAmount = 0.8 };
        SpaceSettings? back = SpaceSettings.TryDecode(on.Encode());
        Check.That(back?.WindowDepth == true && back?.WindowDepthAmount == 0.8, "depth between windows kept in a round trip");
        Check.That(on != new SpaceSettings() && new SpaceSettings { WindowDepthAmount = 0.8 } != new SpaceSettings(), "and counts in equality");
        Check.That(new SpaceSettings { WindowDepthAmount = 7 }.Clamped.WindowDepthAmount == 1
            && new SpaceSettings { WindowDepthAmount = -1 }.Clamped.WindowDepthAmount == 0.1, "the amount held in its range");
        SpaceSettings? older = SpaceSettings.TryDecode(System.Text.Encoding.UTF8.GetBytes("{\"screens\": 2}"));
        Check.That(older?.WindowDepth == false && older?.WindowDepthAmount == WindowDepth.DefaultAmount, "an older file opens with it off");
    }
}
