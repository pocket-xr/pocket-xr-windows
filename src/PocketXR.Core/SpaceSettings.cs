using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PocketXR.Core;

/// <summary>How the screens follow the head, as Pocket XR's Tracking choice has it.</summary>
public enum TrackingMode
{
    /// <summary>The screens stay where they are in the room as the head turns (Pocket XR's default).</summary>
    BodyAnchor,
    /// <summary>The screens drift after the head, so they are always nearly in front.</summary>
    SmoothFollow,
}

public static partial class TrackingModeExt
{
    public static readonly TrackingMode[] AllCases = { TrackingMode.BodyAnchor, TrackingMode.SmoothFollow };

    public static string RawValue(this TrackingMode value) => value switch
    {
        TrackingMode.BodyAnchor => "bodyAnchor",
        _ => "smoothFollow",
    };

    public static TrackingMode? FromRawValue(string? raw) => raw switch
    {
        "bodyAnchor" => TrackingMode.BodyAnchor,
        "smoothFollow" => TrackingMode.SmoothFollow,
        _ => null,
    };
}

/// <summary>
/// How 1 to 3 screens are placed. Every case works for any count: with one screen `row` is "Center" and the two
/// "main" layouts fall back to it.
/// </summary>
public enum ArrangeLayout
{
    /// <summary>Side by side on an arc (Center, Side by side, Three across).</summary>
    Row,
    /// <summary>The first screen large in front, the others smaller beside it (Main + side, Main + two stacked).</summary>
    MainSide,
    /// <summary>One above the other.</summary>
    Stacked,
    /// <summary>Far away and large, like a cinema screen (the others beside it).</summary>
    Theater,
}

public static partial class ArrangeLayoutExt
{
    public static readonly ArrangeLayout[] AllCases =
    {
        ArrangeLayout.Row, ArrangeLayout.MainSide, ArrangeLayout.Stacked, ArrangeLayout.Theater,
    };

    public static string RawValue(this ArrangeLayout value) => value switch
    {
        ArrangeLayout.Row => "row",
        ArrangeLayout.MainSide => "mainSide",
        ArrangeLayout.Stacked => "stacked",
        _ => "theater",
    };

    public static ArrangeLayout? FromRawValue(string? raw) => raw switch
    {
        "row" => ArrangeLayout.Row,
        "mainSide" => ArrangeLayout.MainSide,
        "stacked" => ArrangeLayout.Stacked,
        "theater" => ArrangeLayout.Theater,
        _ => null,
    };
}

/// <summary>The focused screen's outline colour, Pocket XR's Glow colour list.</summary>
public enum GlowColor
{
    Blue,
    White,
    Purple,
    Pink,
    Green,
    Amber,
    Red,
}

public static partial class GlowColorExt
{
    public static readonly GlowColor[] AllCases =
    {
        GlowColor.Blue, GlowColor.White, GlowColor.Purple, GlowColor.Pink, GlowColor.Green, GlowColor.Amber,
        GlowColor.Red,
    };

    public static string RawValue(this GlowColor value) => value switch
    {
        GlowColor.Blue => "blue",
        GlowColor.White => "white",
        GlowColor.Purple => "purple",
        GlowColor.Pink => "pink",
        GlowColor.Green => "green",
        GlowColor.Amber => "amber",
        _ => "red",
    };

    public static GlowColor? FromRawValue(string? raw) => raw switch
    {
        "blue" => GlowColor.Blue,
        "white" => GlowColor.White,
        "purple" => GlowColor.Purple,
        "pink" => GlowColor.Pink,
        "green" => GlowColor.Green,
        "amber" => GlowColor.Amber,
        "red" => GlowColor.Red,
        _ => null,
    };
}

/// <summary>The fade to black at each eye's edges, 0 (off) to 1. Until 0.4.36 it was one of three words.</summary>
public static class EdgeFade
{
    /// <summary>What it is at first: the old Soft, to the pixel's width.</summary>
    public const double Default = 0.7;
    public static readonly (double LowerBound, double UpperBound) Range = (0, 1);

    /// <summary>The amount an old word stood for.</summary>
    public static double? FromWord(string? raw) => raw switch
    {
        "off" => 0,
        "soft" => Default,
        "wide" => 1,
        _ => null,
    };

    /// <summary>The nearest old word, still saved beside the amount so an older version can read the file.</summary>
    public static string Word(double amount) => amount <= 0 ? "off" : amount < 0.85 ? "soft" : "wide";
}

/// <summary>When a game controller's buttons and sticks change the Space.</summary>
public enum ControllerMode
{
    /// <summary>Never.</summary>
    Off,
    /// <summary>Only while the left stick is held pressed in, so a game on a floating screen keeps the controller to itself.</summary>
    Held,
    /// <summary>Always.</summary>
    Always,
}

public static partial class ControllerModeExt
{
    public static readonly ControllerMode[] AllCases = { ControllerMode.Off, ControllerMode.Held, ControllerMode.Always };

    public static string RawValue(this ControllerMode value) => value switch
    {
        ControllerMode.Off => "off",
        ControllerMode.Held => "held",
        _ => "always",
    };

    public static ControllerMode? FromRawValue(string? raw) => raw switch
    {
        "off" => ControllerMode.Off,
        "held" => ControllerMode.Held,
        "always" => ControllerMode.Always,
        _ => null,
    };
}

/// <summary>How the hands aim the pointer.</summary>
public enum HandAim
{
    /// <summary>The hand aims, a pinch clicks.</summary>
    HandRay,
    /// <summary>The head aims (where you look), a pinch anywhere clicks.</summary>
    LookAndPinch,
}

public static partial class HandAimExt
{
    public static readonly HandAim[] AllCases = { HandAim.HandRay, HandAim.LookAndPinch };

    public static string RawValue(this HandAim value) => value switch
    {
        HandAim.HandRay => "handRay",
        _ => "lookAndPinch",
    };

    public static HandAim? FromRawValue(string? raw) => raw switch
    {
        "handRay" => HandAim.HandRay,
        "lookAndPinch" => HandAim.LookAndPinch,
        _ => null,
    };
}

/// <summary>
/// A saved arrangement of the screens. A class here (it holds lists): compares by value, and <see cref="Copy"/> gives
/// the copy a Swift struct makes on assignment.
/// </summary>
public sealed class SpacePreset : IEquatable<SpacePreset>
{
    public Guid Id;
    public string Name;
    public ArrangeLayout Layout;
    public double WidthDeg;
    public double Distance;
    public double Curve;
    /// <summary>Where the Space had been moved to by hand when this was saved (null in one saved before that could be done).</summary>
    public double? OffsetYawDeg;
    public double? OffsetPitchDeg;
    /// <summary>Single screens moved by hand when this was saved (null in one saved before that could be done).</summary>
    public List<double>? ScreenYawDeg;
    public List<double>? ScreenPitchDeg;
    /// <summary>Steady mode's row when this was saved: its size, the gap, the bigger screen and the others' share (null in
    /// one saved before 0.4.29, which leaves Steady mode as it is). Windows only; the Mac ignores these keys.</summary>
    public double? SteadyZoom;
    public double? SteadyGapDeg;
    public int? SteadyBigger;
    public double? SteadyOtherShare;

    /// <summary>Steady mode's values were saved with this one.</summary>
    public bool HasSteady => SteadyZoom != null;

    /// <summary>[id] left out (or null) makes a new one, as the Mac's UUID() default does.</summary>
    public SpacePreset(
        [Optional] Guid? id, string name, ArrangeLayout layout, double widthDeg, double distance, double curve,
        double? offsetYawDeg = null, double? offsetPitchDeg = null, IReadOnlyList<double>? screenYawDeg = null,
        IReadOnlyList<double>? screenPitchDeg = null)
    {
        ScreenYawDeg = screenYawDeg != null ? new List<double>(screenYawDeg) : null;
        ScreenPitchDeg = screenPitchDeg != null ? new List<double>(screenPitchDeg) : null;
        Id = id ?? Guid.NewGuid();
        Name = name;
        Layout = layout;
        WidthDeg = widthDeg;
        Distance = distance;
        Curve = curve;
        OffsetYawDeg = offsetYawDeg;
        OffsetPitchDeg = offsetPitchDeg;
    }

    /// <summary>A copy that shares nothing with this one.</summary>
    public SpacePreset Copy() =>
        new(Id, Name, Layout, WidthDeg, Distance, Curve, OffsetYawDeg, OffsetPitchDeg, ScreenYawDeg, ScreenPitchDeg)
        {
            SteadyZoom = SteadyZoom, SteadyGapDeg = SteadyGapDeg, SteadyBigger = SteadyBigger, SteadyOtherShare = SteadyOtherShare,
        };

    public bool Equals(SpacePreset? other)
    {
        if (other is null) return false;
        return Id == other.Id && Name == other.Name && Layout == other.Layout && WidthDeg == other.WidthDeg
            && Distance == other.Distance && Curve == other.Curve && OffsetYawDeg == other.OffsetYawDeg
            && OffsetPitchDeg == other.OffsetPitchDeg && SpaceSettingsJson.SameList(ScreenYawDeg, other.ScreenYawDeg)
            && SpaceSettingsJson.SameList(ScreenPitchDeg, other.ScreenPitchDeg)
            && SteadyZoom == other.SteadyZoom && SteadyGapDeg == other.SteadyGapDeg && SteadyBigger == other.SteadyBigger
            && SteadyOtherShare == other.SteadyOtherShare;
    }

    public override bool Equals(object? obj) => obj is SpacePreset p && Equals(p);
    public override int GetHashCode() => HashCode.Combine(Id, Name, Layout, WidthDeg, Distance, Curve);
    public static bool operator ==(SpacePreset? a, SpacePreset? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(SpacePreset? a, SpacePreset? b) => !(a == b);

    // The same keys as the Mac's Codable: the four optional ones are left out when null.
    internal void WriteJson(Utf8JsonWriter w, bool sorted)
    {
        var entries = new List<(string Key, Action<Utf8JsonWriter> Write)>
        {
            // The Mac writes a UUID in upper case.
            ("id", x => x.WriteStringValue(Id.ToString().ToUpperInvariant())),
            ("name", x => x.WriteStringValue(Name)),
            ("layout", x => x.WriteStringValue(Layout.RawValue())),
            ("widthDeg", x => x.WriteNumberValue(WidthDeg)),
            ("distance", x => x.WriteNumberValue(Distance)),
            ("curve", x => x.WriteNumberValue(Curve)),
        };
        if (OffsetYawDeg is double yaw) entries.Add(("offsetYawDeg", x => x.WriteNumberValue(yaw)));
        if (OffsetPitchDeg is double pitch) entries.Add(("offsetPitchDeg", x => x.WriteNumberValue(pitch)));
        if (ScreenYawDeg is List<double> yaws) entries.Add(("screenYawDeg", x => SpaceSettingsJson.WriteDoubles(x, yaws)));
        if (ScreenPitchDeg is List<double> pitches) entries.Add(("screenPitchDeg", x => SpaceSettingsJson.WriteDoubles(x, pitches)));
        if (SteadyZoom is double zoom) entries.Add(("steadyZoom", x => x.WriteNumberValue(zoom)));
        if (SteadyGapDeg is double gap) entries.Add(("steadyGapDeg", x => x.WriteNumberValue(gap)));
        if (SteadyBigger is int bigger) entries.Add(("steadyBigger", x => x.WriteNumberValue(bigger)));
        if (SteadyOtherShare is double share) entries.Add(("steadyOtherShare", x => x.WriteNumberValue(share)));
        SpaceSettingsJson.WriteObject(w, entries, sorted);
    }

    // id, name, layout, widthDeg, distance and curve must be there, as on the Mac; the rest may be missing.
    internal static SpacePreset ReadJson(JsonElement o)
    {
        if (o.ValueKind != JsonValueKind.Object) throw new JsonException("a saved arrangement is not an object");
        string idText = SpaceSettingsJson.String(SpaceSettingsJson.Required(o, "id"));
        if (!Guid.TryParse(idText, out Guid id)) throw new JsonException("id is not a UUID");
        string name = SpaceSettingsJson.String(SpaceSettingsJson.Required(o, "name"));
        ArrangeLayout layout = ArrangeLayoutExt.FromRawValue(SpaceSettingsJson.String(SpaceSettingsJson.Required(o, "layout")))
            ?? throw new JsonException("layout is not a known layout");
        double widthDeg = SpaceSettingsJson.Double(SpaceSettingsJson.Required(o, "widthDeg"));
        double distance = SpaceSettingsJson.Double(SpaceSettingsJson.Required(o, "distance"));
        double curve = SpaceSettingsJson.Double(SpaceSettingsJson.Required(o, "curve"));
        double? offsetYawDeg = SpaceSettingsJson.Has(o, "offsetYawDeg", out JsonElement a) ? SpaceSettingsJson.Double(a) : null;
        double? offsetPitchDeg = SpaceSettingsJson.Has(o, "offsetPitchDeg", out JsonElement b) ? SpaceSettingsJson.Double(b) : null;
        List<double>? screenYawDeg = SpaceSettingsJson.Has(o, "screenYawDeg", out JsonElement c) ? SpaceSettingsJson.Doubles(c) : null;
        List<double>? screenPitchDeg = SpaceSettingsJson.Has(o, "screenPitchDeg", out JsonElement d) ? SpaceSettingsJson.Doubles(d) : null;
        return new SpacePreset(id, name, layout, widthDeg, distance, curve, offsetYawDeg, offsetPitchDeg, screenYawDeg, screenPitchDeg)
        {
            SteadyZoom = SpaceSettingsJson.Has(o, "steadyZoom", out JsonElement e) ? SpaceSettingsJson.Double(e) : null,
            SteadyGapDeg = SpaceSettingsJson.Has(o, "steadyGapDeg", out JsonElement f) ? SpaceSettingsJson.Double(f) : null,
            SteadyBigger = SpaceSettingsJson.Has(o, "steadyBigger", out JsonElement g) ? SpaceSettingsJson.Int(g) : null,
            SteadyOtherShare = SpaceSettingsJson.Has(o, "steadyOtherShare", out JsonElement h) ? SpaceSettingsJson.Double(h) : null,
        };
    }
}

/// <summary>
/// Every setting Pocket XR for Windows keeps between runs, the same ones as Pocket XR for Mac. One value written as
/// JSON with the Mac's key names: it is the settings file (Save settings to a file, Restore) and what
/// %LOCALAPPDATA%\Pocket XR\settings.json holds (UserDefaults on the Mac). A missing field in an older file takes its
/// default.
///
/// A class here (it holds lists): it compares by value, and <see cref="Copy"/> gives the copy a Swift struct makes on
/// assignment. Copy before changing a value someone else still holds.
/// </summary>
public sealed class SpaceSettings : IEquatable<SpaceSettings>
{
    // The Space
    /// <summary>Virtual displays, 1 to 6 (ScreenCount.Max; 3 up to 0.4.10). Takes effect when Pocket XR starts.</summary>
    public int Screens = 2;
    public ArrangeLayout Layout = ArrangeLayout.Row;
    /// <summary>Each screen's width as seen, degrees.</summary>
    public double WidthDeg = 40.0;
    /// <summary>Metres from the head.</summary>
    public double Distance = 1.4;
    /// <summary>0 flat, 1 bent round the head like a curved monitor, up to 2.5.</summary>
    public double Curve = 0.0;
    /// <summary>HiDPI virtual displays (twice the pixels). Takes effect when Pocket XR starts.</summary>
    public bool SharperText = false;
    /// <summary>Text size, percent: 100, 125 or 150 (ScreenLook.TextScales), as on the Mac. Above 100 each screen is
    /// drawn at that Windows scale, so text and everything else is larger at the same width as seen, and sharp.</summary>
    public int TextScale = 100;
    public List<SpacePreset> Presets = new();
    /// <summary>
    /// Where the whole Space has been moved to by hand, degrees from where Recentre put it (left and up positive).
    /// Recentre brings it back to 0; with RecentreFollowsTilt off it keeps a height chosen by hand (RecentreHeight).
    /// </summary>
    public double OffsetYawDeg = 0.0;
    public double OffsetPitchDeg = 0.0;
    /// <summary>
    /// Single screens moved by hand, on top of the layout: degrees for each screen in order (left and up positive).
    /// A screen with no entry has not been moved. A change of layout clears them.
    /// </summary>
    public List<double> ScreenYawDeg = new();
    public List<double> ScreenPitchDeg = new();
    /// <summary>
    /// Steady mode: how large the row of screens is drawn on the glasses' flat picture, 1 filling it. Smaller looks
    /// further away; larger runs off the sides (Head scroll slides it).
    /// </summary>
    public double SteadyZoom = 1.0;
    /// <summary>Steady mode: the gap between screens in the row, degrees.</summary>
    public double SteadyGapDeg = 0.6;
    /// <summary>Steady mode: which screen is drawn bigger, 0 none (all the same), 1 the leftmost, 2 the rightmost.</summary>
    public int SteadyBigger = 0;
    /// <summary>Steady mode with a bigger screen: the other screens' width as a share of the bigger one's.</summary>
    public double SteadyOtherShare = 0.7;

    // The picture
    /// <summary>3D side by side: each eye its own picture.</summary>
    public bool Want3D = true;
    /// <summary>Eye distance, millimetres.</summary>
    public double IpdMm = 63.0;
    /// <summary>
    /// Depth between windows (WindowDepth): in 3D, each window on a screen is drawn a little behind the one in front
    /// of it, and the desktop behind them all.
    /// </summary>
    public bool WindowDepth = false;
    /// <summary>How much depth between windows, 0.1 to 1.</summary>
    public double WindowDepthAmount = Core.WindowDepth.DefaultAmount;
    /// <summary>The focused screen's outline, 0 off to 1.</summary>
    public double Glow = 1.0;
    public GlowColor GlowColor = GlowColor.Blue;
    /// <summary>The fade to black at the edges of what you see, 0 (off) to 1 (EdgeFade).</summary>
    public double EdgeFadeAmount = EdgeFade.Default;
    /// <summary>The screens' brightness in the glasses, 0.3 to 1.</summary>
    public double Brightness = 1.0;

    // Head tracking
    public bool HeadTracking = true;
    public TrackingMode TrackingMode = TrackingMode.BodyAnchor;
    /// <summary>Recentre puts the screens where you look, up and down too; off, only sideways.</summary>
    public bool RecentreFollowsTilt = true;
    public bool DrawSmoothing = true;
    /// <summary>The dead zone: how much of a still head's small movement is held back, 0 (none) to 1, which is the
    /// Still lock as it was up to 0.4.38 (RestLock.Amount).</summary>
    public double DeadZone = 1.0;
    /// <summary>How loud the calibration's sounds are, 0 (silent) to 1.</summary>
    public double SoundVolume = 0.8;
    /// <summary>They play through every output this PC has on, not only the one Windows uses: that one may be the glasses,
    /// off the person's head by then (Pierre Zammit heard nothing, 1 January 2027).</summary>
    public bool SoundEverywhere = true;
    /// <summary>The glasses' display delay the pose is predicted across, milliseconds.</summary>
    public double DisplayDelayMs = 8.0;
    /// <summary>The drift trim, degrees a minute the screens turn left (negative: right); HeadFusion.SetTrim.</summary>
    public double DriftTrimDegMin = 0.0;
    /// <summary>Turning the head slides the row of screens (Smooth Follow and Steady mode).</summary>
    public bool HeadScroll = false;
    /// <summary>Taps on the glasses (GlassesTaps): two recentre, three go to the next layout.</summary>
    public bool Taps = false;
    /// <summary>Tap sensitivity, percent, 25 to 300 (GlassesTaps.SetSensitivity): 100 the Steam Deck's values.</summary>
    public int TapSensitivity = 100;
    /// <summary>What the XBX's own buttons do (GlassesButtons): Menu, + and -. The Steam Deck's jobs at first.</summary>
    public ButtonJob ButtonMenu = ButtonJob.Recentre, ButtonPlus = ButtonJob.Brighter, ButtonMinus = ButtonJob.Dimmer;
    /// <summary>Floating screens turned to portrait (1080 x 1920, for code), by number: bit 0 screen 1 ... bit 5 screen 6.
    /// None at first.</summary>
    public int PortraitScreens = 0;
    /// <summary>Where this PC's own screen sits next to the floating screens on the desktop: Left (as before), Below
    /// (a laptop under the glasses' screens), Right or Above.</summary>
    public PcSide PcSide = PcSide.Left;
    /// <summary>Windows' main display (MainDisplay): 0 this PC's screen, 1 to 6 that floating screen.</summary>
    public int MainScreen = MainDisplay.ThisPc;

    /// <summary>Whether floating screen [index] (from 0) is turned to portrait.</summary>
    public bool IsPortrait(int index) => index >= 0 && index < ScreenCount.Max && (PortraitScreens & (1 << index)) != 0;

    /// <summary>Floating screen [index] turned to portrait or back.</summary>
    public void SetPortrait(int index, bool on)
    {
        if (index < 0 || index >= ScreenCount.Max) return;
        PortraitScreens = on ? PortraitScreens | (1 << index) : PortraitScreens & ~(1 << index);
    }
    /// <summary>The pointer jumps to the screen you look at when it is on another screen.</summary>
    public bool PointerFollowsHead = false;

    // Steady mode
    /// <summary>Steady mode uses the glasses' Spatial Anchor (6DoF) where they have it.</summary>
    public bool SteadySixDof = true;
    /// <summary>Steady mode was on when the user last turned it on or off: it comes back on when the glasses connect.
    /// Unplugging and quitting leave it as it is.</summary>
    public bool SteadyOn = false;
    /// <summary>Head tracking over USB HID for the XREAL Air family and VITURE (untested on a Mac).</summary>
    public bool HidTracking = false;

    // The app
    public bool Shortcuts = true;
    public bool LaunchAtLogin = false;
    public bool TourSeen = false;
    /// <summary>The control panel opens on the PC's screen when Pocket XR starts.</summary>
    public bool PanelAtStart = true;
    /// <summary>
    /// The launcher's pinned apps, as paths to the apps (the .app bundles on a Mac), 10 at most. Empty until the first
    /// run picks some.
    /// </summary>
    public List<string> PinnedApps = new();
    /// <summary>The first run has picked the pinned apps (so an emptied list stays empty).</summary>
    public bool PinsChosen = false;
    public ControllerMode ControllerMode = ControllerMode.Held;
    /// <summary>Hand tracking starts with the glasses.</summary>
    public bool HandsOn = false;
    public HandAim HandAim = HandAim.HandRay;
    /// <summary>A pinch that moves scrolls, and one held still first drags; off, a pinch that moves drags.</summary>
    public bool HandScroll = true;
    /// <summary>A scroll's page goes with the hand, as on a touch screen. Off, the hand moves towards what it wants to
    /// see, as with the mouse wheel pressed in: hand down, further down the page (Pierre Zammit, 1 January 2027).</summary>
    public bool HandScrollWithHand = false;
    /// <summary>The air trackpad: how far the pointer goes for a hand's move, 1 (the box in the picture is the screen) to 3.</summary>
    public double HandSpeed = 1;
    public static readonly (double LowerBound, double UpperBound) HandSpeedRange = (1, 3);
    /// <summary>The air trackpad is a trackball (HandTrackball), and how soon it stops.</summary>
    public bool HandTrackball = false;
    public HandFriction HandFriction = HandFriction.Medium;
    /// <summary>
    /// Holding the grab keys (Control and Option on a Mac), moving the mouse moves the Space and scrolling resizes it.
    /// </summary>
    public bool GrabKeys = true;
    /// <summary>"Use only the glasses (turn off this PC's screen)": the PC's own screens are off while the Space is
    /// drawn, and back as it was afterwards (PcScreenOff).</summary>
    public bool GlassesOnlyPcOff = false;
    /// <summary>"Let my phone stream this PC" (Windows): this PC's own host, and the phone link the PC helper was.</summary>
    public bool PhoneStreamsPc = false;
    /// <summary>Readability (ReadabilityMode): one 1440 x 810 screen, as wide as one pixel per glasses pixel.</summary>
    public bool Readability = false;
    /// <summary>What Readability changed, kept to put back when it goes off (null while it is off).</summary>
    public int? ReadabilityBeforeScreens;
    public double? ReadabilityBeforeWidthDeg;
    public List<double>? ReadabilityBeforeScreenYawDeg;
    public List<double>? ReadabilityBeforeScreenPitchDeg;
    /// <summary>The PC helper as its own program has been moved over to the app once (Windows).</summary>
    public bool PhoneHelperMovedOver = false;
    /// <summary>Break reminders (BreakReminder): a note in the glasses after this many minutes of wearing them, 0 off.
    /// Windows only for now.</summary>
    public int BreakMinutes = 0;

    public SpaceSettings() { }

    public static readonly (int LowerBound, int UpperBound) ScreensRange = (1, ScreenCount.Max);
    public static readonly (double LowerBound, double UpperBound) WidthRange = (15.0, 100.0);
    public static readonly (double LowerBound, double UpperBound) DistanceRange = (0.5, 6.0);
    public static readonly (double LowerBound, double UpperBound) CurveRange = (0.0, 2.5);
    public static readonly (double LowerBound, double UpperBound) IpdRange = (54.0, 74.0);
    /// <summary>The job of the XBX's physical button [button] (1 Menu, 2 +, 3 -); any other does nothing.</summary>
    public ButtonJob JobOf(int button) => button switch { 1 => ButtonMenu, 2 => ButtonPlus, 3 => ButtonMinus, _ => ButtonJob.Nothing };

    public static readonly (double LowerBound, double UpperBound) BrightnessRange = (0.3, 1.0);
    public static readonly (double LowerBound, double UpperBound) DelayRange = (0.0, 40.0);
    public static readonly (double LowerBound, double UpperBound) DriftTrimRange = (-6.0, 6.0);
    public static readonly (double LowerBound, double UpperBound) OffsetYawRange = (-90.0, 90.0);
    public const int MaxPinnedApps = 10;
    public static readonly (double LowerBound, double UpperBound) SteadyZoomRange = (0.4, 1.6);
    public static readonly (double LowerBound, double UpperBound) SteadyGapRange = (0.0, 3.0);
    public static readonly (double LowerBound, double UpperBound) SteadyOtherShareRange = (0.45, 0.95);
    public static readonly (double LowerBound, double UpperBound) OffsetPitchRange = (-40.0, 40.0);

    /// <summary>A copy that shares nothing with this one (what assigning a Swift struct gives).</summary>
    public SpaceSettings Copy()
    {
        var s = (SpaceSettings)MemberwiseClone();
        s.Presets = Presets.Select(p => p.Copy()).ToList();
        s.ScreenYawDeg = new List<double>(ScreenYawDeg);
        s.ScreenPitchDeg = new List<double>(ScreenPitchDeg);
        s.PinnedApps = new List<string>(PinnedApps);
        if (ReadabilityBeforeScreenYawDeg != null) s.ReadabilityBeforeScreenYawDeg = new List<double>(ReadabilityBeforeScreenYawDeg);
        if (ReadabilityBeforeScreenPitchDeg != null) s.ReadabilityBeforeScreenPitchDeg = new List<double>(ReadabilityBeforeScreenPitchDeg);
        return s;
    }

    /// <summary>Every value brought inside its range (a hand-edited or older file).</summary>
    public SpaceSettings Clamped
    {
        get
        {
            SpaceSettings s = Copy();
            s.Screens = Math.Min(Math.Max(s.Screens, ScreensRange.LowerBound), ScreensRange.UpperBound);
            s.WidthDeg = Held(s.WidthDeg, WidthRange);
            s.Distance = Held(s.Distance, DistanceRange);
            s.Curve = Held(s.Curve, CurveRange);
            s.TextScale = ScreenLook.Nearest(s.TextScale);
            s.TapSensitivity = Math.Clamp(s.TapSensitivity, GlassesTaps.SensitivityMin, GlassesTaps.SensitivityMax);
            s.PortraitScreens &= (1 << ScreenCount.Max) - 1;
            s.MainScreen = Math.Clamp(s.MainScreen, MainDisplay.ThisPc, MainDisplay.Max);
            s.IpdMm = Held(s.IpdMm, IpdRange);
            s.WindowDepthAmount = Held(s.WindowDepthAmount, Core.WindowDepth.AmountRange);
            s.Glow = Held(s.Glow, (0, 1));
            s.Brightness = Held(s.Brightness, BrightnessRange);
            s.EdgeFadeAmount = Held(s.EdgeFadeAmount, EdgeFade.Range);
            s.DeadZone = Held(s.DeadZone, (0, 1));
            s.SoundVolume = Held(s.SoundVolume, (0, 1));
            s.HandSpeed = Held(s.HandSpeed, HandSpeedRange);
            s.DisplayDelayMs = Held(s.DisplayDelayMs, DelayRange);
            s.DriftTrimDegMin = Held(s.DriftTrimDegMin, DriftTrimRange);
            s.OffsetYawDeg = Held(s.OffsetYawDeg, OffsetYawRange);
            s.OffsetPitchDeg = Held(s.OffsetPitchDeg, OffsetPitchRange);
            s.ScreenYawDeg = s.ScreenYawDeg.Take(ScreensRange.UpperBound).Select(v => Held(v, OffsetYawRange)).ToList();
            s.ScreenPitchDeg = s.ScreenPitchDeg.Take(ScreensRange.UpperBound).Select(v => Held(v, OffsetPitchRange)).ToList();
            s.SteadyZoom = Held(s.SteadyZoom, SteadyZoomRange);
            s.SteadyGapDeg = Held(s.SteadyGapDeg, SteadyGapRange);
            if (s.SteadyBigger is < 0 or > 2) s.SteadyBigger = 0;
            s.SteadyOtherShare = Held(s.SteadyOtherShare, SteadyOtherShareRange);
            s.BreakMinutes = BreakReminder.Nearest(s.BreakMinutes);
            if (s.PinnedApps.Count > MaxPinnedApps) s.PinnedApps = s.PinnedApps.Take(MaxPinnedApps).ToList();
            return s;
        }
    }

    /// <summary>min(max(value, lowerBound), upperBound), as the Mac's clamped has it.</summary>
    private static double Held(double value, (double LowerBound, double UpperBound) range) =>
        HeadMath.Min(HeadMath.Max(value, range.LowerBound), range.UpperBound);

    /// <summary>The Space is as this saved arrangement has it. In Steady mode ([steady]) only Steady mode's row
    /// counts, and an arrangement saved without it never matches.</summary>
    public bool Matches(SpacePreset p, bool steady = false)
    {
        if (steady)
        {
            return p.SteadyZoom is double z && Math.Abs(z - SteadyZoom) < 0.001
                && Math.Abs((p.SteadyGapDeg ?? SteadyGapDeg) - SteadyGapDeg) < 0.001
                && (p.SteadyBigger ?? SteadyBigger) == SteadyBigger
                && (SteadyBigger == 0 || Math.Abs((p.SteadyOtherShare ?? SteadyOtherShare) - SteadyOtherShare) < 0.001);
        }
        bool sameSize = Math.Abs(p.WidthDeg - WidthDeg) < 0.01 && Math.Abs(p.Distance - Distance) < 0.001;
        bool sameShape = Math.Abs(p.Curve - Curve) < 0.001 && p.Layout == Layout;
        bool samePlace = Math.Abs((p.OffsetYawDeg ?? 0) - OffsetYawDeg) < 0.01
            && Math.Abs((p.OffsetPitchDeg ?? 0) - OffsetPitchDeg) < 0.01;
        bool sameScreens = SameMoves(p.ScreenYawDeg ?? (IReadOnlyList<double>)Array.Empty<double>(), ScreenYawDeg)
            && SameMoves(p.ScreenPitchDeg ?? (IReadOnlyList<double>)Array.Empty<double>(), ScreenPitchDeg);
        return sameSize && sameShape && samePlace && sameScreens;
    }

    /// <summary>Two lists of screen moves are the same when every screen's move is, a missing entry counting as none.</summary>
    internal static bool SameMoves(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        for (int i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            double x = i < a.Count ? a[i] : 0;
            double y = i < b.Count ? b[i] : 0;
            if (Math.Abs(x - y) >= 0.01) return false;
        }
        return true;
    }

    /// <summary>A screen has been moved by hand.</summary>
    public bool ScreensMoved =>
        ScreenYawDeg.Any(v => Math.Abs(v) >= 0.01) || ScreenPitchDeg.Any(v => Math.Abs(v) >= 0.01);

    /// <summary>Moves one screen by hand, added to where it already is.</summary>
    public void MoveScreen(int index, double yawDeg, double pitchDeg)
    {
        if (index < 0 || index >= ScreensRange.UpperBound) return;
        while (ScreenYawDeg.Count <= index) ScreenYawDeg.Add(0);
        while (ScreenPitchDeg.Count <= index) ScreenPitchDeg.Add(0);
        ScreenYawDeg[index] += yawDeg;
        ScreenPitchDeg[index] += pitchDeg;
        Assign(Clamped);
    }

    /// <summary>Puts the Space as a saved arrangement has it.</summary>
    public void Apply(SpacePreset p)
    {
        Layout = p.Layout;
        WidthDeg = p.WidthDeg;
        Distance = p.Distance;
        Curve = p.Curve;
        OffsetYawDeg = p.OffsetYawDeg ?? 0;
        OffsetPitchDeg = p.OffsetPitchDeg ?? 0;
        ScreenYawDeg = p.ScreenYawDeg != null ? new List<double>(p.ScreenYawDeg) : new List<double>();
        ScreenPitchDeg = p.ScreenPitchDeg != null ? new List<double>(p.ScreenPitchDeg) : new List<double>();
        if (p.SteadyZoom is double zoom) SteadyZoom = zoom;
        if (p.SteadyGapDeg is double gap) SteadyGapDeg = gap;
        if (p.SteadyBigger is int bigger) SteadyBigger = bigger;
        if (p.SteadyOtherShare is double share) SteadyOtherShare = share;
        Assign(Clamped);
    }

    /// <summary>Saves the Space as it is now under the next free name ("Arrangement 3"), and says the name.</summary>
    public string SaveArrangement()
    {
        int number = Presets.Count + 1;
        string name = $"Arrangement {number}";
        while (Presets.Any(p => p.Name == name))
        {
            number += 1;
            name = $"Arrangement {number}";
        }
        bool moved = ScreensMoved;
        Presets.Add(new SpacePreset(
            name: name, layout: Layout, widthDeg: WidthDeg, distance: Distance, curve: Curve,
            offsetYawDeg: OffsetYawDeg, offsetPitchDeg: OffsetPitchDeg,
            screenYawDeg: moved ? ScreenYawDeg : null, screenPitchDeg: moved ? ScreenPitchDeg : null)
        {
            SteadyZoom = SteadyZoom, SteadyGapDeg = SteadyGapDeg, SteadyBigger = SteadyBigger, SteadyOtherShare = SteadyOtherShare,
        });
        return name;
    }

    /// <summary>Swift's `self = other`: every value taken from [other], which must be a copy nobody else holds.</summary>
    private void Assign(SpaceSettings other)
    {
        Screens = other.Screens;
        Layout = other.Layout;
        WidthDeg = other.WidthDeg;
        Distance = other.Distance;
        Curve = other.Curve;
        SharperText = other.SharperText;
        TextScale = other.TextScale;
        Presets = other.Presets;
        OffsetYawDeg = other.OffsetYawDeg;
        OffsetPitchDeg = other.OffsetPitchDeg;
        ScreenYawDeg = other.ScreenYawDeg;
        ScreenPitchDeg = other.ScreenPitchDeg;
        SteadyZoom = other.SteadyZoom;
        SteadyGapDeg = other.SteadyGapDeg;
        SteadyBigger = other.SteadyBigger;
        SteadyOtherShare = other.SteadyOtherShare;
        Want3D = other.Want3D;
        IpdMm = other.IpdMm;
        WindowDepth = other.WindowDepth;
        WindowDepthAmount = other.WindowDepthAmount;
        Glow = other.Glow;
        GlowColor = other.GlowColor;
        EdgeFadeAmount = other.EdgeFadeAmount;
        Brightness = other.Brightness;
        HeadTracking = other.HeadTracking;
        TrackingMode = other.TrackingMode;
        RecentreFollowsTilt = other.RecentreFollowsTilt;
        DrawSmoothing = other.DrawSmoothing;
        DeadZone = other.DeadZone;
        SoundVolume = other.SoundVolume;
        SoundEverywhere = other.SoundEverywhere;
        DisplayDelayMs = other.DisplayDelayMs;
        DriftTrimDegMin = other.DriftTrimDegMin;
        HeadScroll = other.HeadScroll;
        Taps = other.Taps;
        TapSensitivity = other.TapSensitivity;
        ButtonMenu = other.ButtonMenu;
        ButtonPlus = other.ButtonPlus;
        ButtonMinus = other.ButtonMinus;
        PortraitScreens = other.PortraitScreens;
        PcSide = other.PcSide;
        MainScreen = other.MainScreen;
        PointerFollowsHead = other.PointerFollowsHead;
        SteadySixDof = other.SteadySixDof;
        SteadyOn = other.SteadyOn;
        HidTracking = other.HidTracking;
        Shortcuts = other.Shortcuts;
        LaunchAtLogin = other.LaunchAtLogin;
        TourSeen = other.TourSeen;
        PanelAtStart = other.PanelAtStart;
        PinnedApps = other.PinnedApps;
        PinsChosen = other.PinsChosen;
        ControllerMode = other.ControllerMode;
        HandsOn = other.HandsOn;
        HandAim = other.HandAim;
        HandScroll = other.HandScroll;
        HandScrollWithHand = other.HandScrollWithHand;
        HandSpeed = other.HandSpeed;
        HandTrackball = other.HandTrackball;
        HandFriction = other.HandFriction;
        GrabKeys = other.GrabKeys;
        GlassesOnlyPcOff = other.GlassesOnlyPcOff;
        PhoneStreamsPc = other.PhoneStreamsPc;
        PhoneHelperMovedOver = other.PhoneHelperMovedOver;
        BreakMinutes = other.BreakMinutes;
        Readability = other.Readability;
        ReadabilityBeforeScreens = other.ReadabilityBeforeScreens;
        ReadabilityBeforeWidthDeg = other.ReadabilityBeforeWidthDeg;
        ReadabilityBeforeScreenYawDeg = other.ReadabilityBeforeScreenYawDeg != null ? new List<double>(other.ReadabilityBeforeScreenYawDeg) : null;
        ReadabilityBeforeScreenPitchDeg = other.ReadabilityBeforeScreenPitchDeg != null ? new List<double>(other.ReadabilityBeforeScreenPitchDeg) : null;
    }

    public bool Equals(SpaceSettings? other)
    {
        if (other is null) return false;
        return Screens == other.Screens && Layout == other.Layout && WidthDeg == other.WidthDeg
            && Distance == other.Distance && Curve == other.Curve && SharperText == other.SharperText && TextScale == other.TextScale
            && Presets.SequenceEqual(other.Presets) && OffsetYawDeg == other.OffsetYawDeg
            && OffsetPitchDeg == other.OffsetPitchDeg && SpaceSettingsJson.SameList(ScreenYawDeg, other.ScreenYawDeg)
            && SpaceSettingsJson.SameList(ScreenPitchDeg, other.ScreenPitchDeg) && SteadyZoom == other.SteadyZoom && SteadyGapDeg == other.SteadyGapDeg
            && SteadyBigger == other.SteadyBigger && SteadyOtherShare == other.SteadyOtherShare
            && Want3D == other.Want3D && IpdMm == other.IpdMm && Glow == other.Glow && GlowColor == other.GlowColor
            && WindowDepth == other.WindowDepth && WindowDepthAmount == other.WindowDepthAmount
            && EdgeFadeAmount == other.EdgeFadeAmount && Brightness == other.Brightness && HeadTracking == other.HeadTracking
            && TrackingMode == other.TrackingMode && RecentreFollowsTilt == other.RecentreFollowsTilt
            && DrawSmoothing == other.DrawSmoothing && DeadZone == other.DeadZone && SoundVolume == other.SoundVolume
            && DisplayDelayMs == other.DisplayDelayMs && DriftTrimDegMin == other.DriftTrimDegMin && HeadScroll == other.HeadScroll && Taps == other.Taps && TapSensitivity == other.TapSensitivity
            && ButtonMenu == other.ButtonMenu && ButtonPlus == other.ButtonPlus && ButtonMinus == other.ButtonMinus && PortraitScreens == other.PortraitScreens && PcSide == other.PcSide && MainScreen == other.MainScreen
            && PointerFollowsHead == other.PointerFollowsHead && SteadySixDof == other.SteadySixDof && SteadyOn == other.SteadyOn
            && HidTracking == other.HidTracking && Shortcuts == other.Shortcuts && LaunchAtLogin == other.LaunchAtLogin
            && TourSeen == other.TourSeen && PanelAtStart == other.PanelAtStart
            && PinnedApps.SequenceEqual(other.PinnedApps) && PinsChosen == other.PinsChosen
            && ControllerMode == other.ControllerMode && HandsOn == other.HandsOn && HandAim == other.HandAim && HandScroll == other.HandScroll
            && SoundEverywhere == other.SoundEverywhere && HandSpeed == other.HandSpeed && HandTrackball == other.HandTrackball && HandFriction == other.HandFriction
            && HandScrollWithHand == other.HandScrollWithHand
            && GrabKeys == other.GrabKeys && GlassesOnlyPcOff == other.GlassesOnlyPcOff && PhoneStreamsPc == other.PhoneStreamsPc
            && Readability == other.Readability && ReadabilityBeforeScreens == other.ReadabilityBeforeScreens
            && ReadabilityBeforeWidthDeg == other.ReadabilityBeforeWidthDeg
            && SpaceSettingsJson.SameList(ReadabilityBeforeScreenYawDeg, other.ReadabilityBeforeScreenYawDeg)
            && SpaceSettingsJson.SameList(ReadabilityBeforeScreenPitchDeg, other.ReadabilityBeforeScreenPitchDeg)
            && PhoneHelperMovedOver == other.PhoneHelperMovedOver && BreakMinutes == other.BreakMinutes;
    }

    public override bool Equals(object? obj) => obj is SpaceSettings s && Equals(s);
    public override int GetHashCode() =>
        HashCode.Combine(Screens, Layout, WidthDeg, Distance, Curve, TrackingMode, Presets.Count, PinnedApps.Count);
    public static bool operator ==(SpaceSettings? a, SpaceSettings? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(SpaceSettings? a, SpaceSettings? b) => !(a == b);

    // MARK: - JSON (the Mac's Codable)

    /// <summary>
    /// The settings as JSON (UTF-8), with the Mac's key names. [pretty] is the form a settings file is saved in:
    /// indented, the keys in order.
    /// </summary>
    public byte[] Encode(bool pretty = false)
    {
        using var stream = new MemoryStream();
        var options = new JsonWriterOptions { Indented = pretty, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using (var w = new Utf8JsonWriter(stream, options))
        {
            WriteJson(w, pretty);
        }
        return stream.ToArray();
    }

    private void WriteJson(Utf8JsonWriter w, bool sorted)
    {
        var entries = new List<(string Key, Action<Utf8JsonWriter> Write)>
        {
            ("screens", x => x.WriteNumberValue(Screens)),
            ("layout", x => x.WriteStringValue(Layout.RawValue())),
            ("widthDeg", x => x.WriteNumberValue(WidthDeg)),
            ("distance", x => x.WriteNumberValue(Distance)),
            ("curve", x => x.WriteNumberValue(Curve)),
            ("sharperText", x => x.WriteBooleanValue(SharperText)),
            ("textScale", x => x.WriteNumberValue(TextScale)),
            ("presets", x =>
            {
                x.WriteStartArray();
                foreach (SpacePreset p in Presets) p.WriteJson(x, sorted);
                x.WriteEndArray();
            }),
            ("offsetYawDeg", x => x.WriteNumberValue(OffsetYawDeg)),
            ("offsetPitchDeg", x => x.WriteNumberValue(OffsetPitchDeg)),
            ("screenYawDeg", x => SpaceSettingsJson.WriteDoubles(x, ScreenYawDeg)),
            ("screenPitchDeg", x => SpaceSettingsJson.WriteDoubles(x, ScreenPitchDeg)),
            ("steadyZoom", x => x.WriteNumberValue(SteadyZoom)),
            ("steadyGapDeg", x => x.WriteNumberValue(SteadyGapDeg)),
            ("steadyBigger", x => x.WriteNumberValue(SteadyBigger)),
            ("steadyOtherShare", x => x.WriteNumberValue(SteadyOtherShare)),
            ("want3D", x => x.WriteBooleanValue(Want3D)),
            ("ipdMm", x => x.WriteNumberValue(IpdMm)),
            ("windowDepth", x => x.WriteBooleanValue(WindowDepth)),
            ("windowDepthAmount", x => x.WriteNumberValue(WindowDepthAmount)),
            ("glow", x => x.WriteNumberValue(Glow)),
            ("glowColor", x => x.WriteStringValue(GlowColor.RawValue())),
            ("edgeFade", x => x.WriteStringValue(EdgeFade.Word(EdgeFadeAmount))),
            ("edgeFadeAmount", x => x.WriteNumberValue(EdgeFadeAmount)),
            ("brightness", x => x.WriteNumberValue(Brightness)),
            ("headTracking", x => x.WriteBooleanValue(HeadTracking)),
            ("trackingMode", x => x.WriteStringValue(TrackingMode.RawValue())),
            ("recentreFollowsTilt", x => x.WriteBooleanValue(RecentreFollowsTilt)),
            ("drawSmoothing", x => x.WriteBooleanValue(DrawSmoothing)),
            // The old switch, still saved so an older version can read the file.
            ("stillLock", x => x.WriteBooleanValue(DeadZone > 0)),
            ("deadZone", x => x.WriteNumberValue(DeadZone)),
            ("soundVolume", x => x.WriteNumberValue(SoundVolume)),
            ("soundEverywhere", x => x.WriteBooleanValue(SoundEverywhere)),
            ("displayDelayMs", x => x.WriteNumberValue(DisplayDelayMs)),
            ("driftTrimDegMin", x => x.WriteNumberValue(DriftTrimDegMin)),
            ("headScroll", x => x.WriteBooleanValue(HeadScroll)),
            ("taps", x => x.WriteBooleanValue(Taps)),
            ("tapSensitivity", x => x.WriteNumberValue(TapSensitivity)),
            ("buttonMenu", x => x.WriteStringValue(ButtonMenu.RawValue())),
            ("buttonPlus", x => x.WriteStringValue(ButtonPlus.RawValue())),
            ("buttonMinus", x => x.WriteStringValue(ButtonMinus.RawValue())),
            ("portraitScreens", x => x.WriteNumberValue(PortraitScreens)),
            ("pcSide", x => x.WriteStringValue(PcSide.Raw())),
            ("mainScreen", x => x.WriteNumberValue(MainScreen)),
            ("pointerFollowsHead", x => x.WriteBooleanValue(PointerFollowsHead)),
            ("steadySixDof", x => x.WriteBooleanValue(SteadySixDof)),
            ("steadyOn", x => x.WriteBooleanValue(SteadyOn)),
            ("hidTracking", x => x.WriteBooleanValue(HidTracking)),
            ("shortcuts", x => x.WriteBooleanValue(Shortcuts)),
            ("launchAtLogin", x => x.WriteBooleanValue(LaunchAtLogin)),
            ("tourSeen", x => x.WriteBooleanValue(TourSeen)),
            ("panelAtStart", x => x.WriteBooleanValue(PanelAtStart)),
            ("pinnedApps", x =>
            {
                x.WriteStartArray();
                foreach (string app in PinnedApps) x.WriteStringValue(app);
                x.WriteEndArray();
            }),
            ("pinsChosen", x => x.WriteBooleanValue(PinsChosen)),
            ("controllerMode", x => x.WriteStringValue(ControllerMode.RawValue())),
            ("handsOn", x => x.WriteBooleanValue(HandsOn)),
            ("handAim", x => x.WriteStringValue(HandAim.RawValue())),
            ("handScroll", x => x.WriteBooleanValue(HandScroll)),
            ("handScrollWithHand", x => x.WriteBooleanValue(HandScrollWithHand)),
            ("handSpeed", x => x.WriteNumberValue(HandSpeed)),
            ("handTrackball", x => x.WriteBooleanValue(HandTrackball)),
            ("handFriction", x => x.WriteStringValue(HandFriction.RawValue())),
            ("grabKeys", x => x.WriteBooleanValue(GrabKeys)),
            ("glassesOnlyPcOff", x => x.WriteBooleanValue(GlassesOnlyPcOff)),
            ("phoneStreamsPc", x => x.WriteBooleanValue(PhoneStreamsPc)),
            ("readability", x => x.WriteBooleanValue(Readability)),
            ("phoneHelperMovedOver", x => x.WriteBooleanValue(PhoneHelperMovedOver)),
            ("breakMinutes", x => x.WriteNumberValue(BreakMinutes)),
        };
        // What Readability changed, only while it is on.
        if (ReadabilityBeforeScreens is int rs) entries.Add(("readabilityBeforeScreens", x => x.WriteNumberValue(rs)));
        if (ReadabilityBeforeWidthDeg is double rw) entries.Add(("readabilityBeforeWidthDeg", x => x.WriteNumberValue(rw)));
        if (ReadabilityBeforeScreenYawDeg is List<double> ry) entries.Add(("readabilityBeforeScreenYawDeg", x => SpaceSettingsJson.WriteDoubles(x, ry)));
        if (ReadabilityBeforeScreenPitchDeg is List<double> rp) entries.Add(("readabilityBeforeScreenPitchDeg", x => SpaceSettingsJson.WriteDoubles(x, rp)));
        SpaceSettingsJson.WriteObject(w, entries, sorted);
    }

    /// <summary>
    /// The settings from JSON (UTF-8). A missing key (or a null) takes the default, so older files and newer apps get
    /// along. Throws a JsonException when [data] is not a settings value: not JSON, not an object, or a key holding
    /// the wrong kind of value (as the Mac's decoder throws).
    /// </summary>
    public static SpaceSettings Decode(byte[] data)
    {
        using JsonDocument doc = JsonDocument.Parse(data);
        JsonElement c = doc.RootElement;
        if (c.ValueKind != JsonValueKind.Object) throw new JsonException("the settings are not an object");
        var s = new SpaceSettings();
        JsonElement v;
        if (SpaceSettingsJson.Has(c, "screens", out v)) s.Screens = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "layout", out v))
        {
            s.Layout = ArrangeLayoutExt.FromRawValue(SpaceSettingsJson.String(v)) ?? throw new JsonException("layout");
        }
        if (SpaceSettingsJson.Has(c, "widthDeg", out v)) s.WidthDeg = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "distance", out v)) s.Distance = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "curve", out v)) s.Curve = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "sharperText", out v)) s.SharperText = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "textScale", out v)) s.TextScale = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "presets", out v))
        {
            if (v.ValueKind != JsonValueKind.Array) throw new JsonException("presets is not a list");
            s.Presets = v.EnumerateArray().Select(SpacePreset.ReadJson).ToList();
        }
        if (SpaceSettingsJson.Has(c, "want3D", out v)) s.Want3D = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "ipdMm", out v)) s.IpdMm = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "windowDepth", out v)) s.WindowDepth = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "windowDepthAmount", out v)) s.WindowDepthAmount = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "glow", out v)) s.Glow = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "glowColor", out v))
        {
            s.GlowColor = GlowColorExt.FromRawValue(SpaceSettingsJson.String(v)) ?? throw new JsonException("glowColor");
        }
        if (SpaceSettingsJson.Has(c, "edgeFade", out v))
        {
            s.EdgeFadeAmount = EdgeFade.FromWord(SpaceSettingsJson.String(v)) ?? throw new JsonException("edgeFade");
        }
        if (SpaceSettingsJson.Has(c, "edgeFadeAmount", out v)) s.EdgeFadeAmount = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "brightness", out v)) s.Brightness = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "headTracking", out v)) s.HeadTracking = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "trackingMode", out v))
        {
            s.TrackingMode = TrackingModeExt.FromRawValue(SpaceSettingsJson.String(v)) ?? throw new JsonException("trackingMode");
        }
        if (SpaceSettingsJson.Has(c, "recentreFollowsTilt", out v)) s.RecentreFollowsTilt = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "drawSmoothing", out v)) s.DrawSmoothing = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "stillLock", out v)) s.DeadZone = SpaceSettingsJson.Bool(v) ? 1 : 0;
        if (SpaceSettingsJson.Has(c, "deadZone", out v)) s.DeadZone = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "soundVolume", out v)) s.SoundVolume = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "soundEverywhere", out v)) s.SoundEverywhere = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "displayDelayMs", out v)) s.DisplayDelayMs = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "driftTrimDegMin", out v)) s.DriftTrimDegMin = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "headScroll", out v)) s.HeadScroll = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "taps", out v)) s.Taps = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "tapSensitivity", out v)) s.TapSensitivity = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "buttonMenu", out v)) s.ButtonMenu = ButtonJobExt.FromRawValue(SpaceSettingsJson.String(v)) ?? s.ButtonMenu;
        if (SpaceSettingsJson.Has(c, "buttonPlus", out v)) s.ButtonPlus = ButtonJobExt.FromRawValue(SpaceSettingsJson.String(v)) ?? s.ButtonPlus;
        if (SpaceSettingsJson.Has(c, "buttonMinus", out v)) s.ButtonMinus = ButtonJobExt.FromRawValue(SpaceSettingsJson.String(v)) ?? s.ButtonMinus;
        if (SpaceSettingsJson.Has(c, "portraitScreens", out v)) s.PortraitScreens = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "pcSide", out v)) s.PcSide = PcSideExt.FromRaw(SpaceSettingsJson.String(v));
        if (SpaceSettingsJson.Has(c, "mainScreen", out v)) s.MainScreen = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "pointerFollowsHead", out v)) s.PointerFollowsHead = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "steadySixDof", out v)) s.SteadySixDof = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "steadyOn", out v)) s.SteadyOn = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "hidTracking", out v)) s.HidTracking = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "shortcuts", out v)) s.Shortcuts = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "launchAtLogin", out v)) s.LaunchAtLogin = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "tourSeen", out v)) s.TourSeen = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "offsetYawDeg", out v)) s.OffsetYawDeg = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "offsetPitchDeg", out v)) s.OffsetPitchDeg = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "panelAtStart", out v)) s.PanelAtStart = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "grabKeys", out v)) s.GrabKeys = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "glassesOnlyPcOff", out v)) s.GlassesOnlyPcOff = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "phoneStreamsPc", out v)) s.PhoneStreamsPc = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "readability", out v)) s.Readability = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "readabilityBeforeScreens", out v)) s.ReadabilityBeforeScreens = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "readabilityBeforeWidthDeg", out v)) s.ReadabilityBeforeWidthDeg = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "readabilityBeforeScreenYawDeg", out v)) s.ReadabilityBeforeScreenYawDeg = SpaceSettingsJson.Doubles(v);
        if (SpaceSettingsJson.Has(c, "readabilityBeforeScreenPitchDeg", out v)) s.ReadabilityBeforeScreenPitchDeg = SpaceSettingsJson.Doubles(v);
        if (SpaceSettingsJson.Has(c, "phoneHelperMovedOver", out v)) s.PhoneHelperMovedOver = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "breakMinutes", out v)) s.BreakMinutes = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "pinnedApps", out v))
        {
            if (v.ValueKind != JsonValueKind.Array) throw new JsonException("pinnedApps is not a list");
            s.PinnedApps = v.EnumerateArray().Select(SpaceSettingsJson.String).ToList();
        }
        if (SpaceSettingsJson.Has(c, "pinsChosen", out v)) s.PinsChosen = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "controllerMode", out v))
        {
            s.ControllerMode = ControllerModeExt.FromRawValue(SpaceSettingsJson.String(v)) ?? throw new JsonException("controllerMode");
        }
        if (SpaceSettingsJson.Has(c, "handsOn", out v)) s.HandsOn = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "handAim", out v))
        {
            s.HandAim = HandAimExt.FromRawValue(SpaceSettingsJson.String(v)) ?? throw new JsonException("handAim");
        }
        if (SpaceSettingsJson.Has(c, "handScroll", out v)) s.HandScroll = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "handScrollWithHand", out v)) s.HandScrollWithHand = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "handSpeed", out v)) s.HandSpeed = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "handTrackball", out v)) s.HandTrackball = SpaceSettingsJson.Bool(v);
        if (SpaceSettingsJson.Has(c, "handFriction", out v)) s.HandFriction = HandFrictionExt.FromRawValue(SpaceSettingsJson.String(v)) ?? HandFriction.Medium;
        if (SpaceSettingsJson.Has(c, "steadyZoom", out v)) s.SteadyZoom = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "steadyGapDeg", out v)) s.SteadyGapDeg = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "steadyBigger", out v)) s.SteadyBigger = SpaceSettingsJson.Int(v);
        if (SpaceSettingsJson.Has(c, "steadyOtherShare", out v)) s.SteadyOtherShare = SpaceSettingsJson.Double(v);
        // dann1551's own build (Level 11, December 2026) saved the same choice in this file as steadyMain (0 same size,
        // 1 left bigger, 2 right bigger) and steadySideScale (the other screens' share): taken when the file has none
        // of ours, so moving to this build keeps his sizes. Saving then writes ours.
        if (!SpaceSettingsJson.Has(c, "steadyBigger", out _) && SpaceSettingsJson.Has(c, "steadyMain", out v)) s.SteadyBigger = SpaceSettingsJson.Int(v);
        if (!SpaceSettingsJson.Has(c, "steadyOtherShare", out _) && SpaceSettingsJson.Has(c, "steadySideScale", out v)) s.SteadyOtherShare = SpaceSettingsJson.Double(v);
        if (SpaceSettingsJson.Has(c, "screenYawDeg", out v)) s.ScreenYawDeg = SpaceSettingsJson.Doubles(v);
        if (SpaceSettingsJson.Has(c, "screenPitchDeg", out v)) s.ScreenPitchDeg = SpaceSettingsJson.Doubles(v);
        return s;
    }

    /// <summary>Swift's `try? JSONDecoder().decode(SpaceSettings.self, from:)`: null when [data] is not settings.</summary>
    public static SpaceSettings? TryDecode(byte[] data)
    {
        try
        {
            return Decode(data);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // MARK: - The settings between runs (UserDefaults on the Mac)

    /// <summary>%LOCALAPPDATA%\Pocket XR\settings.json: the same folder as the log.</summary>
    public static string SettingsFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pocket XR", "settings.json");

    /// <summary>
    /// The saved settings, every value inside its range; the defaults when none are saved or the file is not settings.
    /// [file] is for checks; left out, it is SettingsFile.
    /// </summary>
    public static SpaceSettings Load(string? file = null)
    {
        try
        {
            file ??= SettingsFile;
            if (File.Exists(file) && TryDecode(File.ReadAllBytes(file)) is SpaceSettings loaded) return loaded.Clamped;
        }
        catch (Exception)
        {
        }
        return new SpaceSettings();
    }

    /// <summary>
    /// Keeps these settings for the next run. False if the file could not be written. [file] is for checks; left out,
    /// it is SettingsFile.
    /// </summary>
    public bool Save(string? file = null)
    {
        try
        {
            file ??= SettingsFile;
            string? folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string fresh = file + ".new";
            File.WriteAllBytes(fresh, Encode());
            File.Move(fresh, file, true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>Reading and writing the settings' JSON the way the Mac's Codable does.</summary>
internal static class SpaceSettingsJson
{
    /// <summary>The key is there and not null (decodeIfPresent).</summary>
    internal static bool Has(JsonElement o, string key, out JsonElement value) =>
        o.TryGetProperty(key, out value) && value.ValueKind != JsonValueKind.Null;

    internal static JsonElement Required(JsonElement o, string key) =>
        Has(o, key, out JsonElement value) ? value : throw new JsonException(key + " is missing");

    internal static int Int(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Number) throw new JsonException("not a number");
        if (v.TryGetInt32(out int i)) return i;
        // A whole number written as 3.0 is taken, as the Mac takes it.
        double d = v.GetDouble();
        if (d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue) return (int)d;
        throw new JsonException("not a whole number");
    }

    internal static double Double(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Number) throw new JsonException("not a number");
        return v.GetDouble();
    }

    internal static bool Bool(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        throw new JsonException("not true or false");
    }

    internal static string String(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.String) throw new JsonException("not text");
        return v.GetString() ?? "";
    }

    internal static List<double> Doubles(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) throw new JsonException("not a list");
        return v.EnumerateArray().Select(Double).ToList();
    }

    internal static void WriteDoubles(Utf8JsonWriter w, List<double> values)
    {
        w.WriteStartArray();
        foreach (double value in values) w.WriteNumberValue(value);
        w.WriteEndArray();
    }

    internal static void WriteObject(Utf8JsonWriter w, List<(string Key, Action<Utf8JsonWriter> Write)> entries, bool sorted)
    {
        if (sorted) entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        w.WriteStartObject();
        foreach ((string key, Action<Utf8JsonWriter> write) in entries)
        {
            w.WritePropertyName(key);
            write(w);
        }
        w.WriteEndObject();
    }

    /// <summary>Two lists hold the same numbers (both null counts as the same).</summary>
    internal static bool SameList(List<double>? a, List<double>? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i]) return false;
        }
        return true;
    }
}
