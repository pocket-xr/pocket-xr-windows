using System;
using System.Collections.Generic;

namespace PocketXR.Core;

// From Pocket XR for Mac 0.5.17's ScreenExtras.swift: the PC's own screen in the Space. The Mac's file also holds the
// sampling of a screen drawn smaller than its pixels and the pointer's ring (ScreenSampling, PointerLocator); those
// are the Mac renderer's and are not on Windows yet.

/// <summary>
/// "This PC's screen in the glasses": one more screen in the Space showing the PC's own screen (a copy, as Windows'
/// Duplicate would make), to the left of the floating screens, where Windows has it at first. The floating screens
/// keep their numbers 0 to n - 1, so everything that goes by them (the pointer, PC screens) is unchanged; the PC's
/// screen is the one after them.
/// </summary>
public static class OwnScreenPanel
{
    /// <summary>The shapes to lay out: the PC's screen first, so the layout puts it on the left, then the floating screens.</summary>
    public static List<double> Aspects(IReadOnlyList<double> floating, double? own)
    {
        var result = new List<double>(floating.Count + 1);
        if (own is double a && double.IsFinite(a) && a > 0) result.Add(a);
        result.AddRange(floating);
        return result;
    }

    /// <summary>
    /// Placements laid out from [Aspects] (the PC's screen first) put back in the screens' order: the floating
    /// screens first, the PC's screen last.
    /// </summary>
    public static T[] OwnLast<T>(IReadOnlyList<T> laidOut, bool hasOwn)
    {
        var result = new T[laidOut.Count];
        if (!hasOwn || laidOut.Count <= 1)
        {
            for (int i = 0; i < result.Length; i++) result[i] = laidOut[i];
            return result;
        }
        for (int i = 1; i < laidOut.Count; i++) result[i - 1] = laidOut[i];
        result[^1] = laidOut[0];
        return result;
    }

    /// <summary>
    /// Windows only (the Mac's own screen is always left of its floating screens): whether the PC's screen is laid
    /// out before the floating screens, which puts it on the left of a row. With this PC's screen set to the right
    /// of them on the desktop (PcSide.Right) it is laid out after them instead, so the glasses show it on the side
    /// the pointer finds it. Below and Above have no side in a row, and keep the left.
    /// </summary>
    public static bool LaidOutFirst(PcSide side) => side != PcSide.Right;

    /// <summary>
    /// The shapes to lay out with this PC's screen on [side]: [Aspects] (the PC's screen first), or the floating
    /// screens and then the PC's when it is on their right.
    /// </summary>
    public static List<double> Aspects(IReadOnlyList<double> floating, double? own, PcSide side)
    {
        if (LaidOutFirst(side)) return Aspects(floating, own);
        var result = new List<double>(floating);
        if (own is double a && double.IsFinite(a) && a > 0) result.Add(a);
        return result;
    }

    /// <summary>
    /// Placements laid out from [Aspects] with this PC's screen on [side], in the screens' order: the floating
    /// screens first, the PC's screen last (as laid out when it is on their right).
    /// </summary>
    public static T[] OwnLast<T>(IReadOnlyList<T> laidOut, bool hasOwn, PcSide side) =>
        OwnLast(laidOut, hasOwn && LaidOutFirst(side));

    /// <summary>
    /// The least and greatest turn of the head among [panels], degrees: how far Head scroll slides the row. With the
    /// PC's screen kept last but shown on the left, the first and last screens are no longer the row's two ends.
    /// </summary>
    public static (double LowDeg, double HighDeg)? YawRange(IReadOnlyList<PanelPlacement> panels)
    {
        if (panels.Count == 0) return null;
        double low = panels[0].YawDeg, high = panels[0].YawDeg;
        for (int i = 1; i < panels.Count; i++)
        {
            low = HeadMath.Min(low, panels[i].YawDeg);
            high = HeadMath.Max(high, panels[i].YawDeg);
        }
        return (low, high);
    }
}
