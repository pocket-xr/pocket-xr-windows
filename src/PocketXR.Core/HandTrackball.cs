using System;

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
    /// <summary>The time in which a rolling pointer's speed falls to about a third. Let go at 60 degrees a second it
    /// goes on for about 46, 24 and 12 degrees, where the whole screen is 40 wide.</summary>
    public static double RollMs(this HandFriction f) => f switch { HandFriction.Low => 1000, HandFriction.High => 250, _ => 500 };
}

/// <summary>
/// The air trackpad as a trackball (asked by Pierre Zammit, 1 January 2027, as Steam Input does for the Deck's
/// trackpads). The hand pushes the pointer: it goes by how the hand moves and not by where it is.
///
/// A finger lets a trackpad's ball go by lifting, and a hand in the air has nothing to lift from. Closing it or taking
/// it out of the picture did that in 0.4.41, and was too much work. So the speed decides: a slow hand carries the
/// pointer exactly and it stops when the hand does, and a quick push sends it rolling. While it rolls a hand that stops
/// leaves it alone, and one that moves against it or across it slows it or turns it, as a force would. The way back
/// from a push is slower than the push, so it costs little.
///
/// In the angles the gestures work in (HandAirBox), kept on the screen.
/// </summary>
public sealed class HandTrackball
{
    /// <summary>Up to this speed (degrees a second at 100% sensitivity) the hand carries the pointer; above it, it rolls.</summary>
    public const double CarryDegS = 15;
    /// <summary>A hand slower than this is still: the points' own shake must not creep.</summary>
    public const double StillDegS = 0.6;
    public const double FastestDegS = 400;
    /// <summary>A slow hand moves the pointer a little over half as far as a quick one, for the last few pixels.</summary>
    public const double SlowGain = 0.55, SlowDegS = 8, QuickDegS = 40;
    /// <summary>How soon a carried pointer takes the hand's speed: this evens out the camera's pictures.</summary>
    private const double CarryS = 0.04;
    /// <summary>A push against or across a rolling pointer, as a share of its own speed added each second.</summary>
    private const double Force = 7;
    /// <summary>A hand that still goes along, only slower, is slowing it down on purpose: how much of the difference goes each second.</summary>
    private const double Drag = 4;
    /// <summary>A hand that has just come into the picture is on its way to its place, and pushes nothing for this long.</summary>
    public const double SettleMs = 130;
    /// <summary>A hand further than this from where it just was is another hand, or was seen wrongly.</summary>
    public const double JumpDeg = 14;

    public HandAngles At { get; private set; }
    public HandFriction Friction { get; set; } = HandFriction.Medium;
    public double Speed { get; set; } = 1;
    /// <summary>False while something is dragged: the pointer is then only carried, so it can be put down where it should go.</summary>
    public bool Rolls { get; set; } = true;
    public bool Touching => hand != null;
    /// <summary>It moves, or is about to.</summary>
    public bool Moving => velocity != HandAngles.Zero || push != HandAngles.Zero;

    private HandAngles velocity, push, lastStep;
    private HandAngles? hand;
    private double handMs, sinceMs, pushUntilMs, rolledMs;

    /// <summary>The pointer is here (the mouse may have moved it since).</summary>
    public void Place(HandAngles at) => At = Kept(at);

    /// <summary>A picture with the open hand at [now]. The first one only takes hold.</summary>
    public void Touch(HandAngles now, double timeMs)
    {
        double dt = timeMs - handMs;
        if (hand is not HandAngles was || now.Distance(was) > JumpDeg)
        {
            (hand, handMs, sinceMs) = (now, timeMs, timeMs);
            push = lastStep = HandAngles.Zero;
            return;
        }
        if (dt <= 0) return;
        HandAngles step = (now - was).Scaled(1000 / dt);
        // Two pictures' worth: one alone is too rough to throw by.
        HandAngles mean = (step + lastStep).Scaled(0.5);
        (hand, handMs, lastStep) = (now, timeMs, step);
        double size = Size(mean);
        push = size < StillDegS || timeMs - sinceMs < SettleMs ? HandAngles.Zero
            : mean.Scaled(Gain(size) * Speed * Math.Min(1, FastestDegS / size));
        if (!Moving) rolledMs = timeMs;
        pushUntilMs = timeMs + Math.Clamp(dt, HandGlide.MinGapMs, HandGlide.MaxGapMs) * 1.3;
    }

    /// <summary>The hand has the pointer held still, for a pinch: this stops it.</summary>
    public void Hold(HandAngles now, double timeMs)
    {
        velocity = push = lastStep = HandAngles.Zero;
        (hand, handMs) = (now, timeMs);
    }

    /// <summary>The hand closed or went out of the picture: a rolling pointer rolls on.</summary>
    public void Lift()
    {
        hand = null;
        push = lastStep = HandAngles.Zero;
    }

    /// <summary>Moves on to [timeMs]. True when the pointer moved.</summary>
    public bool Roll(double timeMs)
    {
        double dt = Math.Min((timeMs - rolledMs) / 1000, 0.1);
        if (dt <= 0 || !Moving) return false;
        rolledMs = timeMs;
        // No new picture when one was due: nobody knows what the hand does now.
        if (timeMs > pushUntilMs) push = HandAngles.Zero;
        double carry = CarryDegS * Speed, speed = Size(velocity), pushed = Size(push);
        HandAngles before = velocity;
        HandAngles way = speed > 0 ? velocity.Scaled(1 / speed) : HandAngles.Zero;
        double along = push.YawDeg * way.YawDeg + push.PitchDeg * way.PitchDeg;
        if (!Rolls || (speed <= carry && pushed <= carry))
        {
            velocity += (push - velocity).Scaled(1 - Math.Exp(-dt / CarryS));
            if (push == HandAngles.Zero && Size(velocity) < 0.3) velocity = HandAngles.Zero;
        }
        else if (speed <= carry || along >= speed)
        {
            velocity = push;
        }
        else
        {
            HandAngles across = push - way.Scaled(along);
            double change = along < 0 ? along * Force : along > 0 ? -(speed - along) * Drag : 0;
            velocity += across.Scaled(Force * dt) + way.Scaled(change * dt);
            velocity = velocity.Scaled(Math.Exp(-dt * 1000 / Friction.RollMs()));
        }
        HandAngles wanted = At + (before + velocity).Scaled(dt / 2), was = At;
        At = Kept(wanted);
        // An edge stops it that way; along the edge it rolls on.
        velocity = new HandAngles(wanted.YawDeg != At.YawDeg ? 0 : velocity.YawDeg, wanted.PitchDeg != At.PitchDeg ? 0 : velocity.PitchDeg);
        return At != was;
    }

    public void Stop()
    {
        Lift();
        velocity = HandAngles.Zero;
    }

    private static double Gain(double degS)
    {
        double x = Math.Clamp((degS - SlowDegS) / (QuickDegS - SlowDegS), 0, 1);
        return SlowGain + (1 - SlowGain) * x * x * (3 - 2 * x);
    }

    private static double Size(HandAngles a) => a.Distance(HandAngles.Zero);

    private static HandAngles Kept(HandAngles a) => new(
        Math.Clamp(a.YawDeg, -HandAirBox.WidthDeg / 2, HandAirBox.WidthDeg / 2),
        Math.Clamp(a.PitchDeg, -HandAirBox.HeightDeg / 2, HandAirBox.HeightDeg / 2));
}
