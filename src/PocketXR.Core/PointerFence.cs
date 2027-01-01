using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// Keeps the pointer off the glasses' own display. Putting it back four times a second let it show there for a moment
/// each time it was pushed over the edge: a large pointer at the far side of the view, as that display is the whole
/// view (Pierre Zammit, 1 January 2027). Windows can hold the pointer inside one box, so it never leaves.
/// </summary>
public static class PointerFence
{
    /// <summary>The box around all of [screens], when [glasses] is wholly outside it; null when one box cannot keep the
    /// pointer on the screens and off the glasses' display (it sits among them, or is the same place).</summary>
    public static StrayWindows.Box? Around(IEnumerable<StrayWindows.Box> screens, StrayWindows.Box glasses)
    {
        StrayWindows.Box? around = null;
        foreach (StrayWindows.Box b in screens)
        {
            if (b.Width <= 0 || b.Height <= 0) continue;
            around = around is StrayWindows.Box a
                ? new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom)) : b;
        }
        if (around is not StrayWindows.Box all) return null;
        bool apart = glasses.Left >= all.Right || glasses.Right <= all.Left || glasses.Top >= all.Bottom || glasses.Bottom <= all.Top;
        return apart ? all : null;
    }
}
