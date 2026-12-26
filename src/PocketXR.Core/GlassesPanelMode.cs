using System;
using System.Collections.Generic;
using System.Linq;

namespace PocketXR.Core;

/// <summary>A display mode Windows offers: its size in pixels and its refresh rate.</summary>
public readonly record struct DisplayMode(int Width, int Height, int Hz);

/// <summary>
/// The 2D mode VITURE's 1920 x 1200 glasses are asked for. They offer 1920 x 1080 as well, and Windows can come up in
/// it: a tester's Luma Ultra was 1920 x 1080 at 60 Hz on a PC and 1920 x 1200 at 120 Hz on a Mac (25 Dec 2026).
/// Their 3D mode is another picture (3840 x 1080, all the Mac listed there), and is left alone.
/// </summary>
public static class GlassesPanelMode
{
    /// <summary>VITURE glasses with 1920 x 1200 panels. The Luma Ultra (0x1101, 0x1104) is the one seen offering it; the
    /// Luma, Luma Pro and Beast are from VITURE's published figures. Not the Pro: a tester's never offered more than 1080.</summary>
    public static readonly IReadOnlySet<int> TallProducts = new HashSet<int>
    {
        0x1101, 0x1104, 0x1131, 0x1121, 0x1141, Glasses.VitureBeast, Glasses.VitureBeast1201,
    };

    /// <summary>
    /// The mode to change to, or null to leave the display as it is: 1920 x 1200 at the fastest rate in [offered], only
    /// from 1920 x 1080 (another size was somebody's choice, or 3D) and never at a slower rate than now.
    /// </summary>
    public static DisplayMode? Better(Glasses? glasses, DisplayMode now, IReadOnlyList<DisplayMode> offered)
    {
        if (glasses is not Glasses g || g.Family != GlassesFamily.Viture || !TallProducts.Contains(g.Product)) return null;
        if (now.Width != 1920 || now.Height != 1080) return null;
        List<DisplayMode> tall = offered.Where(m => m.Width == 1920 && m.Height == 1200).ToList();
        if (tall.Count == 0) return null;
        DisplayMode best = tall.MaxBy(m => m.Hz);
        return best.Hz + 1 >= now.Hz ? best : null; // 59 and 60 are one rate to Windows
    }
}
