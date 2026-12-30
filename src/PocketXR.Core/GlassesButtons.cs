using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>What a press of one of the XBX's own buttons does.</summary>
public enum ButtonJob
{
    Recentre,
    Brighter,
    Dimmer,
    NextLayout,
    Nothing,
}

public static class ButtonJobExt
{
    public static readonly ButtonJob[] AllCases =
        { ButtonJob.Recentre, ButtonJob.Brighter, ButtonJob.Dimmer, ButtonJob.NextLayout, ButtonJob.Nothing };

    public static string Title(this ButtonJob job) => job switch
    {
        ButtonJob.Recentre => "Recentre",
        ButtonJob.Brighter => "Brighter",
        ButtonJob.Dimmer => "Dimmer",
        ButtonJob.NextLayout => "Next layout",
        _ => "Nothing",
    };

    public static string RawValue(this ButtonJob job) => job switch
    {
        ButtonJob.Recentre => "recentre",
        ButtonJob.Brighter => "brighter",
        ButtonJob.Dimmer => "dimmer",
        ButtonJob.NextLayout => "nextLayout",
        _ => "nothing",
    };

    public static ButtonJob? FromRawValue(string? raw) => raw switch
    {
        "recentre" => ButtonJob.Recentre,
        "brighter" => ButtonJob.Brighter,
        "dimmer" => ButtonJob.Dimmer,
        "nextLayout" => ButtonJob.NextLayout,
        "nothing" => ButtonJob.Nothing,
        _ => null,
    };
}

/// <summary>
/// The XREAL XBX's own buttons, as its MCU reports them on interface 0 while the heartbeat runs. Ported from Pocket XR
/// for Steam Deck 0.7.21 and 0.7.22 (hidimu.py), whose values come from Pierre Zammit's XBX A01+ logs: buttons 1
/// (Menu), 2 (+) and 3 (-), each press three reports within milliseconds, actions 16, 17 and 1 in that order (127
/// presses of 127). So action 16 starts a press; any other action counts as one only when that button has been quiet
/// for 0.3 s, in case other glasses send different ones. On Windows their Menu, + and - did their jobs with 0.4.36 (30 Dec 2026). Used from one thread.
/// </summary>
public sealed class GlassesButtons
{
    public const int Message = 0x6C05, ActionDown = 16;
    public const double PressGapS = 0.3;
    public const double BrightnessStep = 0.1;

    /// <summary>One report: the physical button, the action, and the value that came with it.</summary>
    public readonly record struct Report(int Button, int Action, int Value);

    private readonly Dictionary<int, double> last = new();

    /// <summary>The button report in an MCU frame, or null when it is anything else.</summary>
    public static Report? Parse(byte[] frame) =>
        AirImuProtocol.McuParse(frame) is var (id, data) && id == Message && data.Length >= 9
            ? new Report(data[0], data[4], data[8]) : null;

    /// <summary>Whether [r], seen at [now] seconds, is a new press.</summary>
    public bool Pressed(Report r, double now)
    {
        bool quiet = !last.TryGetValue(r.Button, out double before) || now - before > PressGapS;
        last[r.Button] = now;
        return r.Action == ActionDown || quiet;
    }

    /// <summary>The picture brightness after Brighter (or, with [up] false, Dimmer), held to its range.</summary>
    public static double Stepped(double brightness, bool up)
    {
        double next = Math.Round(brightness + (up ? BrightnessStep : -BrightnessStep), 2);
        return Math.Clamp(next, SpaceSettings.BrightnessRange.LowerBound, SpaceSettings.BrightnessRange.UpperBound);
    }
}
