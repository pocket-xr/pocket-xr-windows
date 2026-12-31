using System;
using System.Collections.Generic;

namespace PocketXR.Core;

// The two gestures made with whole hands, asked for by Pierre Zammit (31 December 2026): both palms shown to the
// camera and closed and opened once, together, for the launcher; one palm closed and opened twice to recentre. They
// are the same for the glasses' camera and for one that faces you, and neither is a pinch, so a pinch is always a click.

/// <summary>What a hand's four fingers are doing together.</summary>
public enum HandShape
{
    /// <summary>Anything else, or not known.</summary>
    Other,
    /// <summary>All four fingers stretched.</summary>
    Open,
    /// <summary>All four fingers curled into the palm.</summary>
    Fist,
}

public static class HandShapes
{
    /// <summary>
    /// The limits on Stretch. Read with the app's own model on Google's test pictures: open hands 1.09 to 1.62 on
    /// every finger; a fist 0.66 to 0.74; a thumb up 0.70 to 0.85; the first finger of an "okay" sign, which is a
    /// pinch, 0.92 with the others from 1.18; a pointing hand 1.35 and the others 0.61 to 0.74.
    /// </summary>
    public const double OpenFrom = 1.05, FistBelow = 0.9, FistFirstFingerBelow = 0.86;

    /// <summary>How far finger [finger] (0 the first to 3 the little one) is stretched: its tip's distance from the
    /// wrist over its middle joint's. [world] is the hand's 21 points in depth too, so it holds however the hand is turned.</summary>
    public static double Stretch(IReadOnlyList<Vec3> world, int finger)
    {
        int joint = 6 + 4 * finger, tip = 8 + 4 * finger;
        return HeadMath.Length(world[tip] - world[0]) / Math.Max(HeadMath.Length(world[joint] - world[0]), 1e-6);
    }

    public static HandShape Of(IReadOnlyList<Vec3> world) => world.Count != 21 ? HandShape.Other
        : Of(Stretch(world, 0), Stretch(world, 1), Stretch(world, 2), Stretch(world, 3));

    /// <summary>The shape from the four fingers' Stretch, the first finger's first.</summary>
    public static HandShape Of(double first, double middle, double ring, double little)
    {
        if (Math.Min(Math.Min(first, middle), Math.Min(ring, little)) >= OpenFrom) return HandShape.Open;
        return first < FistFirstFingerBelow && Math.Max(middle, Math.Max(ring, little)) < FistBelow ? HandShape.Fist : HandShape.Other;
    }
}

/// <summary>
/// The palm gestures, from every hand in the picture. Feed it each frame's hands and do what it returns:
/// ToggleLauncher, Recentre, or nothing.
/// </summary>
public sealed class HandPalms
{
    /// <summary>A palm must have been shown open this long before its closing counts, so a hand only passing through is left out.</summary>
    public const double ShownMs = 200;
    /// <summary>A fist kept longer than this is a hand at rest, not a closing and opening.</summary>
    public const double FistMostMs = 1000;
    /// <summary>One palm: the second opening comes at most this long after the first closing.</summary>
    public const double TwiceMs = 2500;
    /// <summary>Both palms: they close within this of each other.</summary>
    public const double TogetherMs = 500;
    /// <summary>After the launcher, another go is not taken for this long, so closing both hands twice does not open and close it.</summary>
    public const double RestMs = 1500;
    /// <summary>A hand out of the picture this long starts afresh.</summary>
    public const double LostMs = 500;

    private sealed class Track
    {
        public HandPoint At;
        public double SeenMs;
        /// <summary>Since when the palm has been shown open; null before that.</summary>
        public double? ShownSince;
        /// <summary>When the fist now made was closed; null while the hand is not one.</summary>
        public double? ClosedAt;
        /// <summary>The closings that were opened again: when each was closed.</summary>
        public readonly List<double> Done = new();

        public void Clear()
        {
            ShownSince = ClosedAt = null;
            Done.Clear();
        }
    }

    private readonly List<Track> tracks = new();
    private double restUntil = double.NegativeInfinity;

    public HandEventKind? Update(IReadOnlyList<HandPoints> hands, double timeMs)
    {
        tracks.RemoveAll(k => timeMs - k.SeenMs >= LostMs || timeMs < k.SeenMs);
        Follow(hands, timeMs);
        if (timeMs < restUntil)
        {
            foreach (Track k in tracks) k.Clear();
            return null;
        }
        if (tracks.Count == 2 && Newest(tracks[0]) is double a && Newest(tracks[1]) is double b && Math.Abs(a - b) <= TogetherMs)
        {
            // Both must be open again: a hand still closed (or closed a second time) is not done.
            if (tracks[0].ClosedAt != null || tracks[1].ClosedAt != null) return null;
            foreach (Track k in tracks) k.Clear();
            restUntil = timeMs + RestMs;
            return HandEventKind.ToggleLauncher;
        }
        foreach (Track k in tracks)
        {
            if (k.Done.Count < 2) continue;
            // The other hand closing too is a try at the launcher, not a recentre.
            bool alone = !tracks.Exists(o => o != k && (o.Done.Count > 0 || o.ClosedAt != null));
            k.Done.Clear();
            if (alone) return HandEventKind.Recentre;
        }
        return null;
    }

    public void Reset()
    {
        tracks.Clear();
        restUntil = double.NegativeInfinity;
    }

    private static double? Newest(Track k) => k.Done.Count > 0 ? k.Done[^1] : null;

    /// <summary>Puts each hand on its track (the nearest to where it was) and moves the track on.</summary>
    private void Follow(IReadOnlyList<HandPoints> hands, double t)
    {
        int n = Math.Min(hands.Count, 2);
        var free = new List<Track>(tracks);
        if (n == 2 && free.Count == 2
            && Gap(free[0], hands[0]) + Gap(free[1], hands[1]) > Gap(free[1], hands[0]) + Gap(free[0], hands[1])) free.Reverse();
        if (n == 2 && free.Count == 1 && Gap(free[0], hands[1]) < Gap(free[0], hands[0])) free.Insert(0, Add());
        if (n == 1 && free.Count == 2 && Gap(free[1], hands[0]) < Gap(free[0], hands[0])) free.Reverse();
        for (int i = 0; i < n; i++) Step(i < free.Count ? free[i] : Add(), hands[i], t);
    }

    private Track Add()
    {
        var k = new Track();
        tracks.Add(k);
        return k;
    }

    private static double Gap(Track k, HandPoints h) => HandMath.Hypot(k.At.X - h.Centre.X, k.At.Y - h.Centre.Y);

    private static void Step(Track k, HandPoints hand, double t)
    {
        k.At = hand.Centre;
        k.SeenMs = t;
        k.Done.RemoveAll(at => t - at > TwiceMs);
        if (k.ClosedAt is double closed)
        {
            if (t - closed > FistMostMs) k.Clear();
            else if (hand.Shape == HandShape.Open)
            {
                k.Done.Add(closed);
                k.ClosedAt = null;
                k.ShownSince = closed;
            }
            return;
        }
        switch (hand.Shape)
        {
            case HandShape.Open when HandPalm.FacesCamera(hand):
                k.ShownSince ??= t;
                break;
            case HandShape.Open when HandPalm.BackToCamera(hand):
                // What was counted stays: the model can take a hand for the other one for a frame just as it opens.
                k.ShownSince = null;
                break;
            case HandShape.Fist:
                if (k.Done.Count > 0 || (k.ShownSince is double since && t - since >= ShownMs)) k.ClosedAt = t;
                k.ShownSince = null;
                break;
            // Half closed, or edge on for a frame: on the way from one to the other.
        }
    }
}
