using System;

namespace PocketXR.Core;

/// <summary>
/// Fills in the time between two looks at the hand. A laptop's camera gives 10 to 30 pictures a second (17 to 19 on
/// Pierre Zammit's, 1 January 2027), and a pointer or a page moved only then goes in steps. Here each move is spread
/// over the time the next picture takes to come. It costs about one picture's time of lag and nothing else: a click
/// goes to its exact place first (Arrive).
/// </summary>
public sealed class HandGlide
{
    public const double MinGapMs = 15, MaxGapMs = 110;

    /// <summary>How long the pictures take to come, on average.</summary>
    public double GapMs { get; private set; } = 40;
    private double? lastFrame;
    private HandAngles? at;
    private HandAngles from, to;
    private double startMs, endMs;
    private HandAngles pending;
    private double scrolledMs, scrollEndMs;

    /// <summary>A picture has been looked at.</summary>
    public void Frame(double timeMs)
    {
        // A longer wait is a pause, not the camera's rate.
        if (lastFrame is double last && timeMs > last && timeMs - last < 250)
            GapMs += 0.2 * (Math.Clamp(timeMs - last, MinGapMs, MaxGapMs) - GapMs);
        lastFrame = timeMs;
    }

    /// <summary>The pointer is to go to [target], from wherever it has got to. The first time it is simply there.</summary>
    public void Aim(HandAngles target, double timeMs)
    {
        from = at is null ? target : Where(timeMs);
        at ??= from;
        to = target;
        startMs = timeMs;
        endMs = timeMs + GapMs;
    }

    /// <summary>The hand moved [step] more in a scroll.</summary>
    public void Scroll(HandAngles step, double timeMs)
    {
        if (pending == HandAngles.Zero) scrolledMs = timeMs;
        pending += step;
        scrollEndMs = timeMs + GapMs;
    }

    /// <summary>Whether there is anything left to move.</summary>
    public bool Busy => (at is HandAngles a && a != to) || pending != HandAngles.Zero;

    /// <summary>Where the pointer is now (null: it has not moved since) and how much of the scroll to do now.</summary>
    public (HandAngles? Aim, HandAngles Scroll) Step(double timeMs)
    {
        HandAngles? aim = null;
        if (at is HandAngles was)
        {
            HandAngles now = Where(timeMs);
            if (now != was) aim = now;
            at = now;
        }
        HandAngles part = HandAngles.Zero;
        if (pending != HandAngles.Zero)
        {
            double left = scrollEndMs - scrolledMs;
            double share = left <= 0 || timeMs >= scrollEndMs ? 1 : Math.Clamp((timeMs - scrolledMs) / left, 0, 1);
            part = share >= 1 ? pending : pending.Scaled(share);
            pending -= part;
            scrolledMs = timeMs;
        }
        return (aim, part);
    }

    /// <summary>The pointer goes to where it was heading at once (a button is about to go down or up); null when it is there.</summary>
    public HandAngles? Arrive()
    {
        if (at is not HandAngles was || was == to) return null;
        at = from = to;
        return to;
    }

    public void Reset()
    {
        at = null;
        from = to = pending = HandAngles.Zero;
        lastFrame = null;
    }

    private HandAngles Where(double timeMs)
    {
        if (timeMs >= endMs) return to;
        return from + (to - from).Scaled(Math.Clamp((timeMs - startMs) / (endMs - startMs), 0, 1));
    }
}
