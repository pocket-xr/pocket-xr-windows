using PocketXR.Core;

namespace PocketXR.Checks;

/// <summary>When the glasses' picture is no longer held to their refresh (DrawPace).</summary>
internal static class DrawPaceChecks
{
    public static void Run()
    {
        var pace = new DrawPace();
        double t = 10;
        for (int i = 0; i < 200; i++) pace.Shown(t += 1.0 / 60, 60);
        Check.That(!pace.Free, "frames a refresh apart are held to the display");
        // A late frame, then two that catch up.
        pace.Shown(t += 0.05, 60);
        pace.Shown(t += 0.001, 60);
        pace.Shown(t += 0.002, 60);
        pace.Shown(t += 1.0 / 60, 60);
        Check.That(!pace.Free, "two quick frames after a late one are nothing");
        int turns = 0;
        for (int i = 0; i < 20; i++) if (pace.Shown(t += 1.0 / 4000, 60)) turns++;
        Check.That(pace.Free && turns == 1, "4,000 frames a second are not held, said once");
        for (int i = 0; i < 20; i++) pace.Shown(t += 0.5 / 60, 60);
        Check.That(pace.Free, "the timer's own half refresh keeps it on the timer");
        pace.Skipped();
        Check.That(!pace.Shown(t += 1.0 / 30, 60) && pace.Free, "a wait over frames left out is not the display holding them");
        Check.That(pace.Shown(t += 1.0 / 60, 60) && !pace.Free, "a whole refresh between frames: the display holds them again");
        // A display faster than the rate it was opened at is left alone.
        var fast = new DrawPace();
        for (int i = 0; i < 50; i++) fast.Shown(t += 1.0 / 120, 60);
        Check.That(!fast.Free, "120 Hz where 60 was read");
    }
}
