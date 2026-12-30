using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>
/// Windows left on the glasses' own display. It stays part of the desktop, but the Space covers it, so a window there can
/// be neither seen nor reached. Pierre Zammit (30 Dec 2026) used only the glasses with a laptop's screen off: the
/// glasses were Windows' main display until the floating screens came, and "some windows were still in another screen
/// that I had no access to". The sums are here, in pixels; Platform/WindowSweeper moves the windows.
/// </summary>
public static class StrayWindows
{
    public readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    }

    /// <summary>A window belongs to the display its middle is on.</summary>
    public static bool IsOn(Box window, Box display) =>
        display.Contains(window.Left + window.Width / 2, window.Top + window.Height / 2);

    /// <summary>Where a window on [from] goes on [to]: as far from its top left corner as it was, made smaller only when
    /// it does not fit, all of it inside.</summary>
    public static Box Move(Box window, Box from, Box to)
    {
        int width = Math.Min(window.Width, to.Width), height = Math.Min(window.Height, to.Height);
        var (left, top) = WindowFit.Place(to.Left + window.Left - from.Left, to.Top + window.Top - from.Top, width, height,
            to.Left, to.Top, to.Right, to.Bottom);
        return new Box(left, top, left + width, top + height);
    }

    /// <summary>The point nearest to [x], [y] on any of [screens]; null with none.</summary>
    public static (int X, int Y)? Nearest(int x, int y, IEnumerable<Box> screens)
    {
        (int X, int Y)? best = null;
        long least = long.MaxValue;
        foreach (Box b in screens)
        {
            if (b.Width <= 0 || b.Height <= 0) continue;
            int px = Math.Clamp(x, b.Left, b.Right - 1), py = Math.Clamp(y, b.Top, b.Bottom - 1);
            long far = (long)(px - x) * (px - x) + (long)(py - y) * (py - y);
            if (far >= least) continue;
            least = far;
            best = (px, py);
        }
        return best;
    }
}

/// <summary>
/// How often each window has been moved off the glasses' display in a row: a program that keeps putting its window back
/// is left alone after [Limit], rather than fought once a second for ever.
/// </summary>
public sealed class StrayTries
{
    public const int Limit = 3;
    private Dictionary<long, int> tries = new();

    /// <summary>The windows of [there] (all on the glasses' display now) to move this time. One no longer there starts again.</summary>
    public List<long> ToMove(IEnumerable<long> there)
    {
        var next = new Dictionary<long, int>();
        var move = new List<long>();
        foreach (long w in there)
        {
            int n = tries.GetValueOrDefault(w);
            if (n < Limit) move.Add(w);
            next[w] = Math.Min(n + 1, Limit);
        }
        tries = next;
        return move;
    }
}
