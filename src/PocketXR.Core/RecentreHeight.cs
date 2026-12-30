using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// The height of screens moved up or down by hand, at a recentre. Pierre Zammit (30 Dec 2026, XBX A01+ outdoors) had the
/// screens lower than straight ahead, recentred against a sideways drift, and each time they went back up to level. With
/// "Recentre follows head tilt" on (it is at first) the screens' middle now comes to where the head looks, so looking at
/// low screens leaves them low. 0.4.33 kept the height in that case too, and then a double tap no longer brought the
/// screens to a new comfortable position (Pierre, the same day). With the switch off Recentre never takes the head's
/// pitch, so there a height chosen by hand is kept while the head is near it (Kept). A head further away than that cannot
/// see them: it has lost them, or is lying down, and Recentre brings them all the way to the head as before.
/// </summary>
public static class RecentreHeight
{
    /// <summary>
    /// How far, up or down, the head may look from the screens' middle and still keep their height, degrees. A screen
    /// 40 degrees wide is about 22 high and the glasses show about 20, so at 25 it is just out of sight.
    /// </summary>
    public const double KeptWithinDeg = 25.0;

    /// <summary>[headPitchDeg] and [middlePitchDeg] (the screens' middle) are both against the last recentre, up positive.</summary>
    public static bool Kept(SpaceSettings s, double headPitchDeg, double middlePitchDeg) =>
        MovedUpOrDown(s) && Math.Abs(headPitchDeg - middlePitchDeg) <= KeptWithinDeg;

    /// <summary>
    /// How far single screens moved by hand have put the middle of [placed] up from where their layout has it, degrees
    /// (the whole Space's own move is not counted: a recentre undoes it).
    /// </summary>
    public static double MiddleMovedDeg(IReadOnlyList<PanelPlacement> placed, SpaceSettings s)
    {
        var tidy = new PanelPlacement[placed.Count];
        for (int i = 0; i < tidy.Length; i++)
        {
            tidy[i] = placed[i];
            if (i < s.ScreenPitchDeg.Count) tidy[i].PitchDeg -= s.ScreenPitchDeg[i];
        }
        return SpaceLayout.Middle(placed).PitchDeg - SpaceLayout.Middle(tidy).PitchDeg;
    }

    /// <summary>The whole Space, or a screen in it, has been moved up or down by hand.</summary>
    public static bool MovedUpOrDown(SpaceSettings s) =>
        Math.Abs(s.OffsetPitchDeg) >= 0.01 || s.ScreenPitchDeg.Exists(v => Math.Abs(v) >= 0.01);
}
