using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// The sizes tried when SudoVDA is asked for a screen. Pocket XR follows the driver's public header (protocol 0.2.1: 56
/// bytes in, 12 back). A tester's driver that calls itself 0.5.0 refused every screen with error 122, a buffer too small
/// (December 2026), and its header has not been found. So on that error alone the same request is sent again with more
/// room, the added bytes zero, in small steps: the first size taken is close to the driver's own and goes to the log.
/// Any other answer ends it. Not yet tried against such a driver.
/// </summary>
public static class DriverBuffers
{
    public const int Input = 56, Output = 12, TooSmall = 122;

    /// <summary>The sizes, in the order they are tried. More room for the answer first: that cannot change the request.</summary>
    public static readonly IReadOnlyList<(int Input, int Output)> Sizes = new[]
    {
        (Input, Output), (Input, 256), (60, 256), (64, 256), (72, 256), (80, 256), (96, 256), (128, 256), (256, 256), (1024, 1024),
    };

    /// <summary>
    /// Sends the request through [ask] (which gives 0 or Windows' error) from place [first] in Sizes until it is taken or
    /// refused for another reason. The last error, and the place of the last size tried.
    /// </summary>
    public static (int Error, int Place) Ask(int first, Func<int, int, int> ask)
    {
        int place = Math.Clamp(first, 0, Sizes.Count - 1);
        while (true)
        {
            int error = ask(Sizes[place].Input, Sizes[place].Output);
            if (error != TooSmall || place == Sizes.Count - 1) return (error, place);
            place++;
        }
    }
}
