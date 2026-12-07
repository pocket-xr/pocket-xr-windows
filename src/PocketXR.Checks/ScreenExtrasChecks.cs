using System;
using System.Linq;
using System.Text;
using PocketXR.Core;

namespace PocketXR.Checks;

/// <summary>The PC's own screen in the Space, from the Mac's ScreenExtrasChecks (0.5.17). The Mac's file also checks
/// the sampling of a screen drawn smaller than its pixels and the pointer's ring, which are not on Windows yet.</summary>
public static class ScreenExtrasChecks
{
    public static void Run()
    {
        // The PC's own screen in the Space
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78, 1.78 }, 1.54).SequenceEqual(new[] { 1.54, 1.78, 1.78 }), "the PC's screen is laid out first, on the left");
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78 }, null).SequenceEqual(new[] { 1.78 }), "off: the floating screens only");
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78 }, 0).SequenceEqual(new[] { 1.78 }), "a screen of no size is not added");
        Check.That(OwnScreenPanel.OwnLast(new[] { "own", "a", "b" }, hasOwn: true).SequenceEqual(new[] { "a", "b", "own" }), "the floating screens keep their numbers, the PC's comes last");
        Check.That(OwnScreenPanel.OwnLast(new[] { "a", "b" }, hasOwn: false).SequenceEqual(new[] { "a", "b" }), "off: unchanged");
        PanelPlacement[] row = SpaceLayout.Arrange(ArrangeLayout.Row, OwnScreenPanel.Aspects(new[] { 16.0 / 9, 16.0 / 9 }, 1.54),
            widthDeg: 40, distance: 1.4, curve: 0);
        PanelPlacement[] placed = OwnScreenPanel.OwnLast(row, hasOwn: true);
        if (placed.Length == 3)
        {
            Check.That(placed[2].YawDeg > placed[0].YawDeg && placed[2].YawDeg > placed[1].YawDeg, "in a row the PC's screen is left of the floating screens");
        }
        else
        {
            Check.That(false, "three screens laid out");
        }

        // The setting: off in an older settings file, and kept.
        SpaceSettings? old = SpaceSettings.TryDecode(Encoding.UTF8.GetBytes("{\"screens\": 2}"));
        Check.That(old?.OwnScreenInGlasses == false, "the PC's screen in the glasses is off in an older settings file");
        var on = new SpaceSettings();
        on.OwnScreenInGlasses = true;
        SpaceSettings? back = SpaceSettings.TryDecode(on.Encode());
        Check.That(back?.OwnScreenInGlasses == true, "on is kept");

        Windows(placed);
    }

    /// <summary>What Windows adds to the Mac's: this PC's screen has a side (PcSide), the settings are a class, and the
    /// layouts are made for six screens.</summary>
    private static void Windows(PanelPlacement[] placed)
    {
        // The setting under the Mac's key, so a settings file goes from one to the other; a change of it is a change;
        // and it lives through a screen moved by hand (which takes every value from a clamped copy).
        var on = new SpaceSettings { OwnScreenInGlasses = true };
        Check.That(Encoding.UTF8.GetString(on.Encode()).Contains("\"ownScreenInGlasses\":true"), "saved under the Mac's key");
        Check.That(on != new SpaceSettings() && on == on.Copy() && on.Clamped.OwnScreenInGlasses, "on is a change, and a copy keeps it");
        on.MoveScreen(0, 2, 0);
        Check.That(on.OwnScreenInGlasses, "a screen moved by hand leaves it on");

        // This PC's screen set to the right of the floating screens on the desktop: on their right in the glasses too.
        Check.That(OwnScreenPanel.LaidOutFirst(PcSide.Left) && OwnScreenPanel.LaidOutFirst(PcSide.Below) && OwnScreenPanel.LaidOutFirst(PcSide.Above)
            && !OwnScreenPanel.LaidOutFirst(PcSide.Right), "laid out first, but after the floating screens when it is on their right");
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78, 1.78 }, 1.54, PcSide.Left).SequenceEqual(new[] { 1.54, 1.78, 1.78 }), "Left: as the Mac has it");
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78, 1.78 }, 1.54, PcSide.Right).SequenceEqual(new[] { 1.78, 1.78, 1.54 }), "Right: after the floating screens");
        Check.That(OwnScreenPanel.Aspects(new[] { 1.78 }, null, PcSide.Right).SequenceEqual(new[] { 1.78 }) && OwnScreenPanel.Aspects(new[] { 1.78 }, 0, PcSide.Right).SequenceEqual(new[] { 1.78 }),
            "Right, off or of no size: the floating screens only");
        Check.That(OwnScreenPanel.OwnLast(new[] { "own", "a", "b" }, hasOwn: true, PcSide.Below).SequenceEqual(new[] { "a", "b", "own" }), "Below: put last, as on the left");
        Check.That(OwnScreenPanel.OwnLast(new[] { "a", "b", "own" }, hasOwn: true, PcSide.Right).SequenceEqual(new[] { "a", "b", "own" }), "Right: it is last already");
        PanelPlacement[] right = OwnScreenPanel.OwnLast(SpaceLayout.Arrange(ArrangeLayout.Row,
            OwnScreenPanel.Aspects(new[] { 16.0 / 9, 16.0 / 9 }, 1.54, PcSide.Right), widthDeg: 40, distance: 1.4, curve: 0), hasOwn: true, PcSide.Right);
        Check.That(right.Length == 3 && right[2].YawDeg < right[0].YawDeg && right[2].YawDeg < right[1].YawDeg && right[0].YawDeg > right[1].YawDeg,
            "Right: in a row the PC's screen is right of the floating screens, which keep their order");
        Check.That(right.Length == 3 && Check.Near(right[2].Aspect, 1.54) && Check.Near(placed[2].Aspect, 1.54), "the last screen has the PC's shape on either side");

        // Head scroll's range: the PC's screen is kept last but sits on the left, so the row's ends are not its first
        // and last screens. From the first and the last alone the rightmost floating screen was out of reach.
        Check.That(OwnScreenPanel.YawRange(Array.Empty<PanelPlacement>()) == null, "no screens: no range");
        if (placed.Length == 3 && OwnScreenPanel.YawRange(placed) is (double low, double high))
        {
            Check.That(Check.Near(low, placed[1].YawDeg) && Check.Near(high, placed[2].YawDeg), "the range runs from the rightmost floating screen to the PC's screen");
            Check.That(low < Math.Min(placed[0].YawDeg, placed[2].YawDeg), "the first and the last screens alone would stop short of the rightmost");
        }
        else
        {
            Check.That(false, "a range for three screens");
        }

        // The floating screens' places on the desktop come from their own placements, without the PC's: still a row.
        var sizes = new[] { (Width: 1920, Height: 1080), (Width: 1920, Height: 1080) };
        Check.That(placed.Length == 3 && DisplayGrid.Origins(placed[..2], sizes).SequenceEqual(new[] { (0, 0), (1920, 0) }), "the floating screens stay side by side on the desktop");

        // Six floating screens and the PC's are seven, more than the layouts are made for: a row (SpaceLayout.Arrange).
        double[] seven = OwnScreenPanel.Aspects(Enumerable.Repeat(16.0 / 9, ScreenCount.Max).ToArray(), 1.6).ToArray();
        PanelPlacement[] many = OwnScreenPanel.OwnLast(SpaceLayout.Arrange(ArrangeLayout.MainSide, seven, 40, 1.4, 0), hasOwn: true);
        Check.That(many.Length == ScreenCount.Max + 1 && many.All(p => Check.Near(p.PitchDeg, 0)) && many[^1].YawDeg > many[0].YawDeg,
            "six floating screens and the PC's: a row, the PC's on the left");
    }
}
