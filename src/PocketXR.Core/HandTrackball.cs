using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>How hard the trackball is to roll: how soon the pointer stops once the hand has let go.</summary>
public enum HandFriction { Low, Medium, High }

public static class HandFrictionExt
{
    public static readonly HandFriction[] AllCases = { HandFriction.Low, HandFriction.Medium, HandFriction.High };
    public static string RawValue(this HandFriction f) => f switch { HandFriction.Low => "low", HandFriction.High => "high", _ => "medium" };
    public static HandFriction? FromRawValue(string? raw) => raw switch
    {
        "low" => HandFriction.Low, "medium" => HandFriction.Medium, "high" => HandFriction.High, _ => null,
    };
    /// <summary>The time in which the speed falls to about a third. A flick of 60 degrees a second rolls that many
    /// seconds of it: 60, 27 and 12 degrees, where the whole screen is 40 wide.</summary>
    public static double RollMs(this HandFriction f) => f switch { HandFriction.Low => 1000, HandFriction.High => 200, _ => 450 };
}

/// <summary>
/// The air trackpad as a trackball (asked by Pierre Zammit, 1 January 2027, as Steam Input does for the Deck's
/// trackpads): the pointer goes by how far the hand moves and not by where it is, and when the hand lets go while it
/// moves (it closes, or leaves the camera's picture) the pointer rolls on and slows down. So the hand can go back and
/// push again, and never has to reach the picture's edge. In the angles the gestures work in (HandAirBox), kept on the
/// screen.
/// </summary>
public sealed class HandTrackball
{
    /// <summary>Slower than this when it lets go, the hand was putting the pointer somewhere: it stays there.</summary>
    public const double FlickDegS = 15;
    public const double FastestDegS = 400, StopDegS = 1.5;
    /// <summary>The speed is taken over the hand's last moments, as one picture's step is too rough.</summary>
    public const double SpeedOverMs = 120;
    /// <summary>A hand further than this from where it just was is another hand, or was seen wrongly.</summary>
    public const double JumpDeg = 14;

    public HandAngles At { get; private set; }
    public HandFriction Friction { get; set; } = HandFriction.Medium;
    public double Speed { get; set; } = 1;
    public bool Rolling => velocity != HandAngles.Zero;
    public bool Touching => hand != null;
    private HandAngles velocity;
    private HandAngles? hand;
    private double rolledMs;
    private readonly List<(double T, HandAngles At)> trail = new();

    /// <summary>The pointer is here (the mouse may have moved it since).</summary>
    public void Place(HandAngles at)
    {
        At = Kept(at);
        trail.Clear();
    }

    /// <summary>The open hand is at [now]. The first time it only takes hold, and stops a rolling ball.</summary>
    public void Touch(HandAngles now, double timeMs)
    {
        velocity = HandAngles.Zero;
        if (hand is HandAngles was && now.Distance(was) <= JumpDeg)
        {
            At = Kept(At + (now - was).Scaled(Speed));
            trail.Add((timeMs, now));
            trail.RemoveAll(p => p.T < timeMs - SpeedOverMs);
        }
        else
        {
            trail.Clear();
            trail.Add((timeMs, now));
        }
        hand = now;
    }

    /// <summary>The hand has the pointer held still, for a pinch: it moves nothing, and no roll comes of it.</summary>
    public void Hold(HandAngles now)
    {
        velocity = HandAngles.Zero;
        trail.Clear();
        hand = now;
    }

    /// <summary>The hand closed or went out of the picture.</summary>
    public void Lift(double timeMs)
    {
        if (hand == null) return;
        hand = null;
        if (trail.Count >= 2)
        {
            (double t, HandAngles at) = trail[0];
            (double t2, HandAngles at2) = trail[^1];
            // A hand that had stopped, or was last seen long ago, does not throw.
            if (t2 - t >= 25 && timeMs - t2 <= SpeedOverMs)
            {
                HandAngles v = (at2 - at).Scaled(1000 / (t2 - t) * Speed);
                double size = v.Distance(HandAngles.Zero);
                if (size >= FlickDegS * Speed) velocity = size > FastestDegS ? v.Scaled(FastestDegS / size) : v;
            }
        }
        trail.Clear();
        rolledMs = timeMs;
    }

    /// <summary>Rolls on to [timeMs]. True when the pointer moved.</summary>
    public bool Roll(double timeMs)
    {
        if (!Rolling || timeMs <= rolledMs) return false;
        double tau = Friction.RollMs(), dt = timeMs - rolledMs;
        rolledMs = timeMs;
        double left = Math.Exp(-dt / tau);
        HandAngles wanted = At + velocity.Scaled(tau / 1000 * (1 - left));
        At = Kept(wanted);
        // An edge stops it that way; along the edge it rolls on.
        velocity = new HandAngles(wanted.YawDeg != At.YawDeg ? 0 : velocity.YawDeg * left, wanted.PitchDeg != At.PitchDeg ? 0 : velocity.PitchDeg * left);
        if (velocity.Distance(HandAngles.Zero) < StopDegS) velocity = HandAngles.Zero;
        return true;
    }

    public void Stop()
    {
        velocity = HandAngles.Zero;
        hand = null;
        trail.Clear();
    }

    private static HandAngles Kept(HandAngles a) => new(
        Math.Clamp(a.YawDeg, -HandAirBox.WidthDeg / 2, HandAirBox.WidthDeg / 2),
        Math.Clamp(a.PitchDeg, -HandAirBox.HeightDeg / 2, HandAirBox.HeightDeg / 2));
}
