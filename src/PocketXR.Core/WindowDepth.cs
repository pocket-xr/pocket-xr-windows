using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// One window on the desktop as the system lists it: where it is, in the desktop's own pixels (x right, y down), the
/// window it belongs to ([Group]: a dialog or a menu goes with the window that owns it; a window of its own is its
/// own group), and whether it is kept above the others (the taskbar, a menu, a player set to stay on top).
/// </summary>
public readonly record struct DeskWindow(long Id, long Group, double X, double Y, double Width, double Height, bool AlwaysOnTop);

/// <summary>
/// One window's part of one screen: its edges on that screen (0 to 1, the top left 0, 0) and how many levels behind
/// the front it is drawn.
/// </summary>
public readonly record struct WindowLayer(long Id, double X0, double Y0, double X1, double Y1, int Level);

/// <summary>
/// Depth between windows. A floating screen is one flat picture of a desktop, so every window on it is at the screen's
/// own distance. With this on, in 3D, the picture is cut along the windows' edges: the front window stays at the
/// screen's distance, each window behind it is drawn one level further away, and the desktop behind them all. A level
/// further away is the same picture drawn larger and further from the head, so from the middle of the head nothing
/// moves; each eye is a little to one side of the middle, so the two eyes see the levels shifted against each other,
/// as they see real things at different distances.
///
/// Worked out from where the windows are and their order front to back; nothing is read from inside a window.
///
/// Made for Windows first: Pocket XR for Mac has no WindowDepth.swift yet. It is written to the porting rules
/// (docs/PORTING.md: the names, the JSON keys, the checks), so it can go over as it is.
/// </summary>
public static class WindowDepth
{
    /// <summary>The most windows one screen is cut into. Windows further back than these stay with the desktop.</summary>
    public const int MaxLayers = 12;

    /// <summary>The most levels behind the front. Windows further back share the last, and the desktop is one behind.</summary>
    public const int MaxLevels = 6;

    /// <summary>How much depth, the slider in Settings: a fraction of <see cref="FullStep"/> for each level.</summary>
    public static readonly (double LowerBound, double UpperBound) AmountRange = (0.1, 1.0);
    public const double DefaultAmount = 0.5;

    /// <summary>
    /// One level at the full amount, in dioptres (1 / metres): each level is that much less of 1 / distance. Equal
    /// steps of 1 / distance are equal shifts between the eyes whatever the screen's distance: 0.05 with eyes 63 mm
    /// apart is 0.18 degrees a level, about 5 pixels of a 1920 wide eye.
    /// </summary>
    public const double FullStep = 0.05;

    /// <summary>No level is drawn further away than this, metres.</summary>
    public const double Farthest = 50;

    /// <summary>A window showing less than this of itself (square pixels) is taken as hidden.</summary>
    public const double HiddenBelow = 64;

    /// <summary>How long a window takes to settle at a new level, seconds (the time to cover about two thirds of the way).</summary>
    public const double SettleSeconds = 0.12;

    /// <summary>
    /// The windows of one screen, front first: [windows] as the system lists them (front first, the desktop's own
    /// pixels), cut to the screen at [x], [y], [width] by [height]. A window wholly behind others is left out. The
    /// front window is level 0 and each window behind it one more; windows of one group share a level, and so do
    /// those kept above the others (level 0, as they are always in front).
    /// </summary>
    public static List<WindowLayer> Layers(IReadOnlyList<DeskWindow> windows, double x, double y, double width, double height)
    {
        var layers = new List<WindowLayer>();
        if (width <= 0 || height <= 0) return layers;
        var above = new List<(double X0, double Y0, double X1, double Y1)>();
        var levels = new Dictionary<long, int>();
        foreach (DeskWindow w in windows)
        {
            double x0 = Math.Max(w.X, x), y0 = Math.Max(w.Y, y);
            double x1 = Math.Min(w.X + w.Width, x + width), y1 = Math.Min(w.Y + w.Height, y + height);
            if (x1 <= x0 || y1 <= y0) continue;
            var rect = (x0, y0, x1, y1);
            if (Showing(rect, above) < Math.Min(HiddenBelow, (x1 - x0) * (y1 - y0))) continue;
            above.Add(rect);
            int level = 0;
            if (!w.AlwaysOnTop && !levels.TryGetValue(w.Group, out level))
            {
                level = Math.Min(levels.Count, MaxLevels - 1);
                levels[w.Group] = level;
            }
            if (layers.Count < MaxLayers)
                layers.Add(new WindowLayer(w.Id, (x0 - x) / width, (y0 - y) / height, (x1 - x) / width, (y1 - y) / height, level));
        }
        return layers;
    }

    /// <summary>The desktop's level: one behind the deepest window on the screen.</summary>
    public static int DesktopLevel(IReadOnlyList<WindowLayer> layers)
    {
        int deepest = 0;
        foreach (WindowLayer l in layers) deepest = Math.Max(deepest, l.Level);
        return Math.Min(deepest + 1, MaxLevels);
    }

    /// <summary>
    /// How many times further from the head than the screen itself a level is drawn, for a screen [distance] metres
    /// away: 1 at level 0. [level] need not be whole (a window on its way between two levels).
    /// </summary>
    public static double Scale(double level, double amount, double distance)
    {
        if (level <= 0 || amount <= 0 || distance <= 0) return 1;
        double nearness = 1 / distance - level * amount * FullStep;
        return Math.Max(1, 1 / (distance * Math.Max(nearness, 1 / Farthest)));
    }

    /// <summary>
    /// How far a level is shifted between the two eyes' pictures against the screen itself, in radians, for eyes [ipd]
    /// metres apart looking straight at it: what the depth is seen by.
    /// </summary>
    public static double ShiftRad(double level, double amount, double distance, double ipd)
    {
        if (distance <= 0) return 0;
        double far = distance * Scale(level, amount, distance);
        return 2 * (Math.Atan(ipd / 2 / distance) - Math.Atan(ipd / 2 / far));
    }

    /// <summary>[level] moved toward [target] over [seconds], settling as <see cref="SettleSeconds"/> says.</summary>
    public static double Settle(double level, double target, double seconds)
    {
        if (seconds <= 0) return level;
        double next = target + (level - target) * Math.Exp(-seconds / SettleSeconds);
        return Math.Abs(next - target) < 0.005 ? target : next;
    }

    /// <summary>How much of [rect] is not under any of [above], in square pixels.</summary>
    private static double Showing((double X0, double Y0, double X1, double Y1) rect, List<(double X0, double Y0, double X1, double Y1)> above)
    {
        var parts = new List<(double X0, double Y0, double X1, double Y1)> { rect };
        foreach (var a in above)
        {
            var left = new List<(double X0, double Y0, double X1, double Y1)>();
            foreach (var p in parts)
            {
                if (a.X0 >= p.X1 || a.X1 <= p.X0 || a.Y0 >= p.Y1 || a.Y1 <= p.Y0)
                {
                    left.Add(p);
                    continue;
                }
                // What is left of p around a: the strips above and below it, then those beside it.
                if (a.Y0 > p.Y0) left.Add((p.X0, p.Y0, p.X1, a.Y0));
                if (a.Y1 < p.Y1) left.Add((p.X0, a.Y1, p.X1, p.Y1));
                double top = Math.Max(a.Y0, p.Y0), bottom = Math.Min(a.Y1, p.Y1);
                if (a.X0 > p.X0) left.Add((p.X0, top, a.X0, bottom));
                if (a.X1 < p.X1) left.Add((a.X1, top, p.X1, bottom));
            }
            parts = left;
            if (parts.Count == 0) return 0;
        }
        double area = 0;
        foreach (var p in parts) area += (p.X1 - p.X0) * (p.Y1 - p.Y0);
        return area;
    }
}

/// <summary>
/// The level each window of one screen is drawn at now: a window that changes level (another was brought in front of
/// it) moves there over a moment rather than jumping. A window seen for the first time starts at its level.
/// </summary>
public sealed class WindowDepthLevels
{
    private readonly Dictionary<long, double> shown = new();
    private double desktop = -1;

    /// <summary>
    /// The levels to draw [layers] at, [seconds] after the last call, in the same order; and the desktop's.
    /// </summary>
    public (double[] Windows, double Desktop) Step(IReadOnlyList<WindowLayer> layers, double seconds)
    {
        var now = new double[layers.Count];
        var kept = new Dictionary<long, double>();
        for (int i = 0; i < layers.Count; i++)
        {
            WindowLayer l = layers[i];
            now[i] = shown.TryGetValue(l.Id, out double was) ? WindowDepth.Settle(was, l.Level, seconds) : l.Level;
            kept[l.Id] = now[i];
        }
        shown.Clear();
        foreach (var k in kept) shown[k.Key] = k.Value;
        int target = WindowDepth.DesktopLevel(layers);
        desktop = desktop < 0 ? target : WindowDepth.Settle(desktop, target, seconds);
        return (now, desktop);
    }
}
