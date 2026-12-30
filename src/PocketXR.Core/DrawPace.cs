namespace PocketXR.Core;

/// <summary>
/// Tells when Windows stops holding the glasses' picture to their refresh. A tester's log (0.4.30, RTX 5080, glasses at
/// 60 Hz) had it drawn 2,000 to 4,600 times a second: each frame was taken at once and the next asked for at once, which
/// keeps the graphics card busy for nothing. While that goes on the drawing thread waits on its own timer, half a
/// refresh, as it does after a frame that was not drawn.
///
/// One on the drawing thread; not thread safe.
/// </summary>
public sealed class DrawPace
{
    /// <summary>Frames closer together than this part of a refresh are too quick. A frame that was late can leave one or two.</summary>
    public const double Quick = 0.25;
    public const int QuickFrames = 4;
    /// <summary>Held to the refresh again: frames at least this part of one apart, against the half the timer gives.</summary>
    public const double Paced = 0.75;

    private double? last;
    private int quick;

    /// <summary>The frames are not held to the refresh: wait on the timer before the next one.</summary>
    public bool Free { get; private set; }

    /// <summary>A frame was left out, nothing having changed: the time to the next one says nothing about the display.</summary>
    public void Skipped() => last = null;

    /// <summary>A frame was shown at [now], seconds, on a display of [hz]. True when [Free] changed.</summary>
    public bool Shown(double now, double hz)
    {
        double? before = last;
        last = now;
        if (before is not double b || hz <= 0) return false;
        double part = (now - b) * hz;
        if (Free)
        {
            if (part < Paced) return false;
            Free = false;
            quick = 0;
            return true;
        }
        quick = part < Quick ? quick + 1 : 0;
        if (quick < QuickFrames) return false;
        Free = true;
        return true;
    }
}
