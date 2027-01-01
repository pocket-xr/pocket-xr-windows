using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using PocketXR.Core;

namespace PocketXR;

/// <summary>
/// The settings, kept as one JSON file (%LOCALAPPDATA%\Pocket XR\settings.json). The windows read S and change it
/// through Update; the controller listens to Changed.
/// </summary>
public sealed class SettingsStore
{
    private readonly bool persist;

    public SpaceSettings S { get; private set; }

    /// <summary>The settings changed: the old value, then the new one. Raised on the thread that made the change.</summary>
    public event Action<SpaceSettings, SpaceSettings>? Changed;

    /// <summary>[persist] false keeps the settings in memory only (windows drawn to picture files).</summary>
    public SettingsStore(bool persist = true)
    {
        this.persist = persist;
        S = persist ? SpaceSettings.Load().Clamped : new SpaceSettings();
    }

    /// <summary>Changes a copy of the settings with [change], then takes it if anything is different.</summary>
    public void Update(Action<SpaceSettings> change) => Update(change, save: true);

    /// <summary>As <see cref="Update(Action{SpaceSettings})"/>; [save] false leaves the file to be written by
    /// <see cref="SaveNow"/> (a move by hand, 60 changes a second, is written once when it ends).</summary>
    public void Update(Action<SpaceSettings> change, bool save)
    {
        SpaceSettings next = S.Copy();
        change(next);
        Set(next, save);
    }

    public void Set(SpaceSettings next) => Set(next, save: true);

    private void Set(SpaceSettings next, bool save)
    {
        next = next.Clamped;
        if (next == S) return;
        SpaceSettings old = S;
        S = next;
        if (persist && save) next.Save();
        else if (persist) unsaved = true;
        Changed?.Invoke(old, next);
    }

    private bool unsaved;

    /// <summary>Writes the settings file if a change was left unwritten.</summary>
    public void SaveNow()
    {
        if (!unsaved) return;
        unsaved = false;
        S.Save();
    }

    /// <summary>The settings as a file's contents (Save settings to a file).</summary>
    public byte[] Exported() => S.Encode(pretty: true);

    /// <summary>Takes settings from a file's contents; false if it is not a Pocket XR settings file.</summary>
    public bool Restore(byte[] data)
    {
        SpaceSettings? loaded = SpaceSettings.TryDecode(data);
        if (loaded == null) return false;
        Set(loaded);
        return true;
    }

    public void Reset()
    {
        var fresh = new SpaceSettings { TourSeen = S.TourSeen };
        Set(fresh);
    }
}

/// <summary>One display on the map of displays: the PC's own screen or a floating screen. The glasses' own display is
/// left out, as nothing is to be done on it.</summary>
public sealed record DisplayTile(
    /// <summary>-1 the PC's own screen, else the floating screen's index (0 is "Screen 1").</summary>
    int Id,
    string Title,
    /// <summary>Where Windows has it, in pixels: x right, y down.</summary>
    Rect Frame)
{
    public bool IsOwn => Id < 0;
}

/// <summary>What is true right now, for the windows to show. Written only by the controller, on the main thread, which
/// then calls Notify once.</summary>
public sealed class AppState
{
    /// <summary>Something here changed.</summary>
    public event Action? Changed;
    public void Notify() => Changed?.Invoke();

    /// <summary>The glasses' name, null with none plugged in.</summary>
    public string? GlassesName;
    public Glasses? Glasses;
    /// <summary>The glasses' display as Windows has it, such as "3840 x 1080, 60 Hz"; null while it is not there.</summary>
    public string? DisplayText;
    /// <summary>The glasses' picture is 3D side by side now.</summary>
    public bool Stereo;
    /// <summary>Frames drawn on the glasses a second.</summary>
    public double Fps;
    /// <summary>Head tracking reports are arriving.</summary>
    public bool TrackingOn;
    /// <summary>"Use the glasses' buttons": Pocket XR has let go of the glasses' USB HID (no stream, no heartbeat).</summary>
    public bool GlassesButtons;

    /// <summary>
    /// The glasses show a 2D picture and Pocket XR cannot switch them to 3D side by side (no settings link on a PC: the
    /// Air family and the XBX), so distance and eye distance, which change only the 3D picture, do nothing that can be
    /// seen (a tester's XBX A01+ stayed 1920 x 1080 while 3D was turned on, 24 Nov 2026).
    /// </summary>
    public bool DepthUnseen => Glasses is Glasses g && !g.ControlLink && DisplayText != null && !Stereo;

    /// <summary>Why, for the controls that are turned off then.</summary>
    public const string DepthUnseenWhy = "These glasses show a 2D picture, and Pocket XR can't switch them to 3D side by side (they have no settings link on a PC). " +
        "Distance and eye distance change only the 3D picture, so they do nothing here. If the glasses have a 3D mode of their own, turning it on there " +
        "makes their display 3840 x 1080 and these work.";
    /// <summary>Head tracking reports a second.</summary>
    public int ImuHz;
    /// <summary>The gyro's bias has been learnt from stillness.</summary>
    public bool BiasReady;
    /// <summary>A hold-still calibration's zero is in use; one can be made now; one is being made; and how it stands or
    /// went, in one line (null: none this session).</summary>
    public bool Calibrated;
    public bool CanCalibrate;
    public bool Calibrating;
    public string? CalibrationNote;
    /// <summary>Where the head points against the recentred forward, degrees (left and up positive).</summary>
    public double YawDeg, PitchDeg;
    /// <summary>The head itself at this moment since the last recentre, with how far it leans sideways (right positive),
    /// for the artificial horizon; null with no head tracking.</summary>
    public Func<(double Yaw, double Pitch, double Roll)>? HeadNow;
    /// <summary>The glasses' settings link is open.</summary>
    public bool LinkOpen;
    /// <summary>The glasses' settings are being changed.</summary>
    public bool Busy;
    /// <summary>Steady mode is on (the glasses hold the picture themselves).</summary>
    public bool Steady;
    /// <summary>These glasses can do Steady mode.</summary>
    public bool SteadyAvailable;
    /// <summary>A virtual display driver Pocket XR can use is installed (floating screens can be made).</summary>
    public bool DriverReady;
    /// <summary>With no floating screens, the glasses show the PC's own screen as the one panel.</summary>
    public bool ShowingOwnScreen;
    /// <summary>0.4.15: the glasses are this PC's only screen (no monitor or built-in screen of its own).</summary>
    public bool GlassesOnly;
    /// <summary>Shortcuts Windows would not give Pocket XR because another app already uses their keys (by id).</summary>
    public HashSet<string> ShortcutsTaken = new();
    /// <summary>Why not, in plain words, when DriverReady is false.</summary>
    public string DriverWhy = "";
    /// <summary>The virtual display driver's name, and the most displays it makes as far as is known (null: not known,
    /// up to 6 are offered). SudoVDA: its maxMonitors, 10 when not set; Parsec: 8.</summary>
    public string? DriverName;
    public int? DriverLimit;
    /// <summary>Floating screens (virtual displays) that exist now.</summary>
    public int VirtualScreens;
    /// <summary>Screens captured and showing a picture.</summary>
    public int Capturing;
    /// <summary>The pointer has been on a floating screen this session (a tick in the tour).</summary>
    public bool PointerVisitedScreen;
    public bool Recentred;
    /// <summary>One line saying where things stand, as the tray icon shows it.</summary>
    public string StatusLine = "Plug in your glasses.";
    /// <summary>With glasses on USB but no display of theirs: why none was taken, for the Glasses page. Null otherwise.</summary>
    public string? DisplayWhy;
    /// <summary>"Let my phone stream this PC": where it stands, null while it is off.</summary>
    public string? PhoneStatus;
    /// <summary>The screen count was changed and needs Pocket XR opened again.</summary>
    public bool NeedsRestart;
    /// <summary>The screens as they are drawn now: where each sits in the Space (moved by hand included).</summary>
    public IReadOnlyList<PanelPlacement> Panels = Array.Empty<PanelPlacement>();
    /// <summary>The glasses' view: each eye's field of view up and down, degrees, and its width over its height.</summary>
    public double ViewFovYDeg = 38.0;
    public double ViewAspect = 16.0 / 9;
    /// <summary>Every display as Windows has arranged it, for a map of where the pointer can go.</summary>
    public IReadOnlyList<DisplayTile> DisplayTiles = Array.Empty<DisplayTile>();
    /// <summary>The floating screen the pointer is on (its index), null on the PC's own screen.</summary>
    public int? PointerScreen;
    /// <summary>The launcher is showing on a floating screen.</summary>
    public bool LauncherOpen;
    /// <summary>Pocket mode: the PC's own screens are black and the pointer is kept on the floating screens.</summary>
    public bool PocketMode;
    /// <summary>A game controller is connected: its name, else null.</summary>
    public string? ControllerName;
    /// <summary>Hand tracking: running, how many hands are seen now, and one line on where it stands.</summary>
    public bool HandsRunning;
    public int HandsSeen;
    public string HandsStatus = "";
    /// <summary>The glasses have a camera Windows can open.</summary>
    public bool HandsCameraFound;
    /// <summary>Hand tracking exists in this version of Pocket XR (false until it is built for Windows: the settings
    /// window then says so and its buttons that start it are off).</summary>
    public bool HandsAvailable;
    /// <summary>Game controllers are read in this version of Pocket XR (false until that is built for Windows).</summary>
    public bool ControllerAvailable;
    /// <summary>The cameras that are not the glasses', by name, as Windows lists them now.</summary>
    public IReadOnlyList<string> HandsCameras = Array.Empty<string>();
    /// <summary>The camera chosen for hand tracking: -1 the glasses' own, else an index into HandsCameras.</summary>
    public int HandsCamera = -1;
    /// <summary>The camera in use faces the person: the air trackpad, not the hand ray.</summary>
    public bool HandsFacing;
    /// <summary>The glasses' camera was chosen, there is none, and another camera is used in its place.</summary>
    public bool HandsFellBack;
    /// <summary>The hand aim's calibration: its dots are up now, one has been kept, and how the last one went in one line.</summary>
    public bool HandsCalibrating;
    public bool HandsCalibrated;
    public string? HandsCalibrationResult;
    /// <summary>The air trackpad's reach: waiting for the pinch that sets it, and one has been set.</summary>
    public bool HandsSettingReach;
    public bool HandsReachSet;

    public string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev";
}

/// <summary>A change to the Space made from the tray menu, a shortcut or a window.</summary>
public enum SpaceAdjust { Bigger, Smaller, Nearer, Further, MoreCurve, LessCurve, NextLayout }

/// <summary>What the windows can ask the app to do.</summary>
public interface IAppActions
{
    void Recentre();
    void Adjust(SpaceAdjust a);
    void SetSteady(bool on);
    /// <summary>Moves the whole Space by hand, degrees (left and up positive). Added to what is already there.</summary>
    void NudgeSpace(double yawDeg, double pitchDeg);
    /// <summary>Moves one screen by hand (its index), degrees, added to where it already is.</summary>
    void NudgeScreen(int index, double yawDeg, double pitchDeg);
    /// <summary>Puts every screen moved by hand back in its place in the layout.</summary>
    void ResetScreenMoves();
    /// <summary>ResetScreenMoves, and the whole Space back at its usual height (which Recentre may keep: RecentreHeight).</summary>
    void LineUp();
    /// <summary>Measures the glasses' drift while they lie still, and keeps it for this model.</summary>
    void CalibrateDrift();
    /// <summary>Puts the pointer in the middle of a floating screen (its index), or of the PC's own screen with null.</summary>
    void MovePointer(int? toScreen);
    void OpenControlPanel();
    /// <summary>Shows the launcher on the floating screen the pointer is on, or hides it.</summary>
    void ToggleLauncher();
    void SetPocketMode(bool on);
    /// <summary>Starts or stops hand tracking now.</summary>
    void SetHands(bool on);
    void OpenTour();
    void OpenSettings();
    void SendLogs();
    void SaveGlassesReport();
    void ExportSettings();
    void ImportSettings();
    /// <summary>Opens Windows' own display settings.</summary>
    void OpenDisplaySettings();
    /// <summary>Opens the window that tells how to get the virtual display driver floating screens need.</summary>
    void OpenDriverHelp();
    /// <summary>Starts the download of Parsec's virtual display driver in the browser.</summary>
    void DownloadDriver();
    void RestartApp();
    void Quit();
    /// <summary>Chooses the camera for hand tracking: -1 the glasses' own, else an index into AppState.HandsCameras.</summary>
    void ChooseHandsCamera(int index);
    /// <summary>Shows the hand aim's five dots on the floating screen the pointer is on, or puts the calibration back to the estimate.</summary>
    void BeginHandCalibration();
    void ResetHandCalibration();
    /// <summary>Waits for the pinch that sets the air trackpad's reach, or puts its box back where it rests.</summary>
    void BeginHandReach();
    void ResetHandReach();
    /// <summary>Opens Windows Settings at the camera's privacy page.</summary>
    void OpenCameraSettings();
    /// <summary>Gives a shortcut new keys. Null when it was done, else why not, in plain words.</summary>
    string? ChangeShortcut(string id, ShortcutKeys keys);
    /// <summary>Puts a shortcut back to the keys it comes with ([id] null: every shortcut).</summary>
    void ResetShortcut(string? id);
    /// <summary>Lets go of every shortcut while new keys are being pressed in Settings (so Pocket XR's own keys can
    /// be pressed there too), or takes them again.</summary>
    void PauseShortcuts(bool paused);
    /// <summary>Opens the next PC screen: another computer's desktop streamed into a window (Moonlight's protocol).</summary>
    void OpenPcScreen() { }
    /// <summary>"Let my phone stream this PC": this PC's own host and the phone link (what the PC helper was), on or off.</summary>
    void SetPhoneStreams(bool on) { }
    /// <summary>Lets go of the glasses' USB HID so their own buttons work (brightness), or takes it back.</summary>
    void SetGlassesButtons(bool on) { }
    /// <summary>Every phone allowed on this PC is forgotten: each asks again, and pairs again with this PC's host.</summary>
    void ForgetPhones() { }
    /// <summary>Runs the PC screens setup for Apollo (Windows asks for admin rights).</summary>
    void SetUpApollo() { }
}

/// <summary>Actions that do nothing: for windows drawn to picture files.</summary>
public sealed class NoActions : IAppActions
{
    public void Recentre() { }
    public void Adjust(SpaceAdjust a) { }
    public void SetSteady(bool on) { }
    public void NudgeSpace(double yawDeg, double pitchDeg) { }
    public void NudgeScreen(int index, double yawDeg, double pitchDeg) { }
    public void ResetScreenMoves() { }
    public void LineUp() { }
    public void CalibrateDrift() { }
    public void MovePointer(int? toScreen) { }
    public void OpenControlPanel() { }
    public void ToggleLauncher() { }
    public void SetPocketMode(bool on) { }
    public void SetHands(bool on) { }
    public void OpenTour() { }
    public void OpenSettings() { }
    public void SendLogs() { }
    public void SaveGlassesReport() { }
    public void ExportSettings() { }
    public void ImportSettings() { }
    public void OpenDisplaySettings() { }
    public void OpenDriverHelp() { }
    public void DownloadDriver() { }
    public void RestartApp() { }
    public void Quit() { }
    public void ChooseHandsCamera(int index) { }
    public void BeginHandCalibration() { }
    public void ResetHandCalibration() { }
    public void BeginHandReach() { }
    public void ResetHandReach() { }
    public void OpenCameraSettings() { }
    public string? ChangeShortcut(string id, ShortcutKeys keys) => null;
    public void ResetShortcut(string? id) { }
    public void PauseShortcuts(bool paused) { }
}

/// <summary>The shortcuts, in one place for the tray menu, the settings window and the tour to show. Each comes as
/// Ctrl+Alt and a key and works in any app; the keys can be changed in Settings (ShortcutChoices).</summary>
public sealed record Shortcut(string Id, string Title, ShortcutKeys Usual, bool Repeats = false)
{
    /// <summary>The keys in use now: the person's choice, else the usual ones.</summary>
    public ShortcutKeys Current => ShortcutChoices.Get(Id) ?? Usual;
    public string Keys => Current.Text;
    public uint VirtualKey => Current.VirtualKey;
    public uint Modifiers => Current.Modifiers;
    public bool Changed => Current != Usual;

    public static readonly Shortcut[] Defaults =
    {
        new("recentre", "Recentre", ShortcutKeys.CtrlAlt(0x52)),
        new("steady", "Steady mode", ShortcutKeys.CtrlAlt(0x53)),
        new("bigger", "Bigger", ShortcutKeys.CtrlAlt(0xBB), true),
        new("smaller", "Smaller", ShortcutKeys.CtrlAlt(0xBD), true),
        new("nearer", "Nearer", ShortcutKeys.CtrlAlt(0xDD), true),
        new("further", "Further", ShortcutKeys.CtrlAlt(0xDB), true),
        new("moreCurve", "More curve", ShortcutKeys.CtrlAlt(0xBE), true),
        new("lessCurve", "Less curve", ShortcutKeys.CtrlAlt(0xBC), true),
        new("layout", "Next layout", ShortcutKeys.CtrlAlt(0x4C)),
        // The saved arrangements in turn, the name shown in the glasses (dann1551's own build had three on Ctrl+Alt+7, 8
        // and 9; digits are AltGr's braces on German keyboards, so one key steps through them instead).
        new("arrangement", "Next saved arrangement", ShortcutKeys.CtrlAlt(0x24)),
        // The screen on either side to the middle, in Steady mode too, where Ctrl+Alt and the pointer slide the row
        // (SHINEx9, December 2026). Page Up and Down, not the arrows: Ctrl+Alt and an arrow turns the screen on some
        // Intel graphics.
        new("rowLeft", "Screen on the left to the middle", ShortcutKeys.CtrlAlt(0x21)),
        new("rowRight", "Screen on the right to the middle", ShortcutKeys.CtrlAlt(0x22)),
        new("depth", "3D on or off", ShortcutKeys.CtrlAlt(0x44)),
        new("pointer", "Pointer to the screen I look at", ShortcutKeys.CtrlAlt(0x50)),
        new("launcher", "Launcher", ShortcutKeys.CtrlAlt(0x20)),
        new("pocket", "Pocket mode", ShortcutKeys.CtrlAlt(0x4B)),
        new("hands", "Hand tracking", ShortcutKeys.CtrlAlt(0x48)),
        // A way out that needs nothing on screen: Pocket XR stops and puts this PC's screen, the displays and the
        // glasses back as they were. Asked for after a tester could not see Task Manager to close it (dann1551,
        // 9 Dec 2026). Backspace, not Q: Ctrl+Alt is AltGr, and AltGr+Q types @ on German keyboards.
        new("quit", "Quit and put the screens back", ShortcutKeys.CtrlAlt(0x08)),
    };

    public static Shortcut[] All => Defaults;

    public static Shortcut Find(string id) => Array.Find(Defaults, s => s.Id == id) ?? Defaults[0];
}

/// <summary>How numbers are said in the windows.</summary>
public static class SettingsFormat
{
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    public static string Degrees(double v) => Math.Round(v).ToString("0", Inv) + "°";
    public static string Metres(double v) => v.ToString("0.0", Inv) + " m";
    /// <summary>"Flat" at 0, else how far towards the strongest curve.</summary>
    public static string Curve(double v)
    {
        double top = SpaceSettings.CurveRange.UpperBound;
        return v <= 0.0001 || top <= 0 ? "Flat" : Math.Round(v / top * 100).ToString("0", Inv) + " %";
    }
    /// <summary>"Off" at 0, else a percentage.</summary>
    public static string Glow(double v) => v <= 0.0001 ? "Off" : Percent(v);
    public static string TenthDegrees(double v) => v.ToString("0.0", Inv) + "°";
    public static string SignedDegrees(double v) => v.ToString("+0.0;-0.0", Inv) + "°";
    public static string Percent(double v) => Math.Round(v * 100).ToString("0", Inv) + " %";
    public static string Millimetres(double v) => Math.Round(v).ToString("0", Inv) + " mm";
    /// <summary>The drift trim, right positive: "Off", "1.5 right" (degrees a minute).</summary>
    public static string Trim(double right) => Math.Abs(right) < 0.05 ? "Off"
        : Math.Abs(right).ToString("0.0", Inv) + (right > 0 ? " right" : " left");
    public static string Milliseconds(double v) => Math.Round(v).ToString("0", Inv) + " ms";
}
