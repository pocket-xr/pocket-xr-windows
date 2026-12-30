using System;

namespace PocketXR.Core;

/// <summary>
/// Whether Recentre keeps the height the screens were moved to by hand. Pierre Zammit (30 Dec 2026, XBX A01+ outdoors)
/// had the screens lower than straight ahead, recentred against a sideways drift, and each time the screens went back up.
/// So with a height chosen by hand and the head near it, Recentre is sideways only. A head further away than that cannot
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

    /// <summary>The whole Space, or a screen in it, has been moved up or down by hand.</summary>
    public static bool MovedUpOrDown(SpaceSettings s) =>
        Math.Abs(s.OffsetPitchDeg) >= 0.01 || s.ScreenPitchDeg.Exists(v => Math.Abs(v) >= 0.01);
}
