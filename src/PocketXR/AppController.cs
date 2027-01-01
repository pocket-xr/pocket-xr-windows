using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PocketXR.Core;
using PocketXR.Hands;
using PocketXR.Platform;
using PocketXR.Ui;
using PocketXR.Windows;

namespace PocketXR;

/// <summary>
/// Pocket XR on a PC: finds the glasses, makes the floating screens, captures them, tracks the head and draws the
/// Space on the glasses. Lives in the notification area, with a control panel, a settings window and the tour.
/// </summary>
public sealed class AppController : IAppActions, IHandsHost, IDisposable
{
    public readonly SettingsStore Store = new();
    public readonly AppState State = new();

    private readonly Application app;
    private readonly Dispatcher ui;
    private MessageWindow? messages;
    private IntPtr iconIdle, iconLit;
    private PxWindow? controlPanel, settingsWindow, tourWindow;
    private Window? trayMenu;
    private LauncherController? launcher;
    private PocketMode? pocket;
    private ControllerInput? controllerInput;
    private SpaceGrab? grab;
    private EdgeHint? edgeHint;
    /// <summary>A short note in the glasses: a break reminder, or the saved arrangement a shortcut put.</summary>
    private GlassesNote? note;
    private readonly BreakReminder breaks = new();
    private HandTracking? hands;
    private bool panelShownBeforePocket;
    // "Let my phone stream this PC": this PC's own host, the phone link (the PC helper's jobs) and the sound keeper.
    private PcHost.HostServer? phoneHost;
    private PcHost.PhoneLink? phoneLink;
    private PcHost.SoundKeeper? soundKeeper;
    private bool phoneStarting;
    private PxWindow? pinWindow;
    private DispatcherTimer? timer;
    private EventWaitHandle? showSignal, quitSignal;

    private Glasses? glasses;
    private HeadFusion? fusion;
    private HeadPose? headPose;
    private ImuReader? imu;
    private HidImuReader? hidImu;
    /// <summary>The Luma Ultra's head pose, from a separate glasses bridge when one runs.</summary>
    private PoseReader? poseReader;
    private SettingsControl? settings;
    private SettingsControl.State settingsState = new();
    private Render.GlassesPicture? picture;
    private VirtualDisplays? displays;
    private List<DisplayInfo> floating = new();
    private DisplayInfo? glassesDisplay;
    /// <summary>The PC's own screen when it is what the glasses show (no floating screens), else null.</summary>
    private DisplayInfo? mirrored;
    private DispatcherTimer? arrangeTimer;
    /// <summary>Windows shows the same desktop on the glasses as on another screen (Duplicate).</summary>
    private bool glassesMirrored;
    private double lastExtendAsked = double.NegativeInfinity;
    private readonly string? standIn;
    private bool quitting;
    private bool resumingSteady, resumeStarted;
    private readonly bool resumeSteady;
    private int ticks;

    /// <summary>When the glasses' display was last seen to go, null while it is there.</summary>
    private double? glassesGoneSince;
    /// <summary>When the glasses were last asked to change mode (3D, Steady mode), or Pocket XR started: for a while
    /// after, their display and even their USB connection come and go, and none of that is an unplugging.</summary>
    private double modeAskedAt = Now;
    private const double DisplayGoneGraceS = 8.0;

    /// <summary>Steady mode: the row's slide along the canvas, by Head scroll or by hand, in the canvas's own degrees.</summary>
    private readonly SteadyScroll steadyRow = new();
    /// <summary>When the drawing thread last stepped <see cref="steadyRow"/>.</summary>
    private double? steadyStepAt;

    // What a frame needs, worked out when the settings change and not on every frame. Read by the render thread.
    private readonly object frameGate = new();
    private PanelPlacement[] placements = Array.Empty<PanelPlacement>();
    private TrackingOptions trackingOptions = new(new SpaceSettings());
    private Render.RenderOptions renderOptions = new();
    private double framePeriod = 1.0 / 60;
    private bool frameSteady, frameHeadScroll;

    private int? pointerScreen;
    private (int Index, double Since)? lookedAt;

    private static double Now => HeadFusion.SystemUptime;

    /// <summary>[standIn] is a test: a real monitor (its number, 1 or 2...) stands in for the glasses' display, and
    /// shows the PC's main screen as one floating screen. For a PC with no USB-C port that carries video.</summary>
    public AppController(Application app, bool resumeSteady, string? standIn = null)
    {
        this.app = app;
        this.resumeSteady = resumeSteady;
        resumingSteady = resumeSteady;
        this.standIn = standIn;
        ui = app.Dispatcher;
        Chime.Played += () => ui.BeginInvoke(State.Notify);
    }

    // MARK: start and stop

    public void Start()
    {
        Log.P($"Pocket XR for Windows {State.Version} starting, {RuntimeInformation.OSDescription}, from {Environment.ProcessPath}");
        // This copy's record, so a later start of another version can ask it to quit (RunningCopy).
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Program.RunningFile)!);
            File.WriteAllText(Program.RunningFile, RunningCopy.Text(State.Version, Environment.ProcessPath ?? "", Environment.ProcessId));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.P($"start: running record: {e.Message}"); }
        ShortcutChoices.Load();
        messages = new MessageWindow();
        int size = MessageWindow.SmallIconSize;
        iconIdle = MessageWindow.GlassesIcon(size, lit: false);
        iconLit = MessageWindow.GlassesIcon(size, lit: true);
        messages.ShowTray(iconIdle, "Pocket XR");
        messages.TrayClick += OpenControlPanel;
        messages.TrayMenu += (x, y) =>
        {
            trayMenu?.Close();
            trayMenu = TrayMenu.Show(Store, State, this, x, y);
        };
        RegisterShortcuts();
        hands = new HandTracking(Store, State, this, ui);
        Store.Changed += (old, now) => ui.BeginInvoke(() => SettingsChanged(old, now));
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;

        // A second start of Pocket XR asks this one to show its control panel.
        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "PocketXR.show");
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "PocketXR.quit");
        var waiter = new Thread(() =>
        {
            var both = new WaitHandle[] { showSignal, quitSignal };
            while (!quitting)
            {
                int which = WaitHandle.WaitAny(both, 500);
                if (quitting) break;
                if (which == 0) ui.BeginInvoke(OpenControlPanel);
                else if (which == 1)
                {
                    Log.P("quit asked from outside (PocketXR --quit)");
                    ui.BeginInvoke(Quit);
                }
            }
        }) { IsBackground = true, Name = "Pocket XR show" };
        waiter.Start();

        VirtualDisplays.DriverInfo? driver = VirtualDisplays.Probe(out string why);
        State.DriverReady = driver != null;
        State.DriverWhy = why;
        DriverFound(driver);
        Log.P(driver != null
            ? $"virtual display driver: {driver.Name}, version {driver.Version}, watchdog {driver.WatchdogTimeoutS} s, " +
              $"makes at most {driver.MaxScreens?.ToString() ?? "an unknown number of"} displays"
            : $"virtual display driver: {why}");

        // Pocket XR stopped last time with this PC's screen off (a crash): put back first.
        PcScreen.RecoverAtStart();
        Recompute();
        ScreensChanged();
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        if (Store.S.PanelAtStart) OpenControlPanel();
        State.ControllerAvailable = true; // written and checked by arithmetic; not yet tried with a real controller
        controllerInput = new ControllerInput(Store, State, this);
        controllerInput.Start();
        grab = new SpaceGrab(() => Store.S.GrabKeys && floating.Count > 0 && !quitting,
            (yaw, pitch) => MoveSpace(yaw, pitch, save: false), () => Store.SaveNow());
        // Someone who used the PC helper as its own program: the app takes its jobs over, once, with the switch on.
        if (!Store.S.PhoneHelperMovedOver && PcHost.OldHelper.Present)
        {
            // It started with Windows: so does the app now, or phones would lose this PC after a restart.
            bool atSignIn = PcHost.OldHelper.StartsWithWindows;
            Log.P($"old PC helper found: Pocket XR takes its jobs over (Let my phone stream this PC: on{(atSignIn ? "; starts with Windows in its place" : "")})");
            Store.Update(s => { s.PhoneStreamsPc = true; s.PhoneHelperMovedOver = true; if (atSignIn) s.LaunchAtLogin = true; });
        }
        if (Store.S.PhoneStreamsPc) StartPhone();
        if (Store.S.Taps) SetTaps(true);
        if (Tour.OpensByItself(Store.S.TourSeen))
        {
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.6) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                OpenTour();
            };
            later.Start();
        }
    }

    /// <summary>"Use only the glasses": when the PC's own screens are turned off and put back (PcScreenOff).</summary>
    private readonly PcScreenOff pcScreenOff = new();
    /// <summary>Why the switch is on but nothing was turned off, as last logged (each reason once).</summary>
    private string pcScreenWaiting = "";
    /// <summary>Stops Pocket XR and Windows changing the displays back and forth for ever (DisplayChangeGuard).</summary>
    private readonly DisplayChangeGuard changeGuard = new();
    /// <summary>The displays as last logged, so each change to them is logged once.</summary>
    private string lastDisplaysLogged = "";

    /// <summary>
    /// Whether Pocket XR may ask Windows to change the displays now ([what], for the log). Not when it has asked too
    /// often lately: then Windows and Pocket XR are answering each other's changes (DisplayChangeGuard).
    /// </summary>
    private bool MayChangeDisplays(string what)
    {
        if (changeGuard.May(Now)) return true;
        if (changeGuard.JustPaused)
            Log.P($"displays: Pocket XR has asked Windows for {DisplayChangeGuard.Limit} display changes in {DisplayChangeGuard.WindowS:0} s and they keep " +
                $"changing; it stops changing the displays for {DisplayChangeGuard.PauseS:0} s (held back: {what}). Displays now: {Displays.Describe(Displays.List())}");
        return false;
    }

    /// <summary>
    /// "Use only the glasses (turn off this PC's screen)": the PC's own screens off while the Space is drawn with
    /// floating screens, back as it was as soon as it is not (PcScreenOff, PcScreen).
    /// </summary>
    private void UpdatePcScreen()
    {
        if (quitting || standIn != null) return;
        bool shown = picture != null && glassesDisplay != null && !glassesMirrored;
        bool settingOn = Store.S.GlassesOnlyPcOff;
        // Only looked at when it matters: the switch on, or the screen held off.
        if (!settingOn && !pcScreenOff.Held) return;
        bool active = PcScreen.AnyActive();
        PcScreenOff.Step step = pcScreenOff.Next(settingOn, shown, floating.Count, active);
        // Said once when the switch has nothing to do, so a log shows why (Pierre's of 30 Dec 2026 said nothing).
        string waiting = !settingOn || pcScreenOff.Held || step != PcScreenOff.Step.None || pcScreenOff.Yielded ? ""
            : !shown ? "the Space is not drawn on the glasses"
            : floating.Count == 0 ? "there are no floating screens, so nothing would be left to see"
            : !active ? "no screen of this PC's own is on" : "";
        if (waiting.Length > 0 && waiting != pcScreenWaiting) Log.P($"this PC's screen: nothing to turn off now: {waiting}");
        pcScreenWaiting = waiting;
        switch (step)
        {
            case PcScreenOff.Step.TurnOff:
            {
                // Not while a floating screen is a copy of another display: the desktop is extended first (ScreensChangedNow),
                // and this comes again when Windows says the displays changed.
                if (FloatingCopied(Displays.List()) != null) return;
                if (!MayChangeDisplays("turn this PC's screen off")) return;
                int index = MainDisplay.FloatingIndex(Store.S.MainScreen, floating.Count);
                if (index < 0) index = 0;
                string main = floating[index].GdiName;
                bool ok = PcScreen.TurnOff(main, out int count, out string why);
                pcScreenOff.Done(step, ok);
                Log.P(ok
                    ? $"this PC's screen: {(count == 1 ? "off" : $"all {count} off")} while the Space is drawn (Use only the glasses); {main} is the main display"
                    : $"this PC's screen: not turned off: {why}; not tried again until the Space stops");
                break;
            }
            case PcScreenOff.Step.Restore:
                RestorePcScreen(!settingOn ? "Use only the glasses was turned off" : "the Space is not drawn now");
                break;
            case PcScreenOff.Step.LetGo:
                PcScreen.LetGo();
                pcScreenOff.Done(step, true);
                Log.P("this PC's screen: came back on outside Pocket XR (Win+P or Windows' Settings); left on until the Space stops");
                break;
        }
    }

    /// <summary>The PC's own screens back as they were, if Pocket XR has it off.</summary>
    private void RestorePcScreen(string why)
    {
        if (!pcScreenOff.Held) return;
        bool ok = PcScreen.Restore(out string after);
        pcScreenOff.Done(PcScreenOff.Step.Restore, ok);
        Log.P($"this PC's screen: back on ({why}): {after}");
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        Volatile.Write(ref lastDisplayChange, Now);
        ui.BeginInvoke(ScreensChanged);
        AskDepthWhenQuiet();
    }

    /// <summary>The displays have not changed for [DisplayQuietS] seconds.</summary>
    private bool DisplaysQuiet => Now - Volatile.Read(ref lastDisplayChange) >= DisplayQuietS;
    private double lastDisplayChange = Now;
    private const double DisplayQuietS = 4.0;
    private DispatcherTimer? depthTimer;

    /// <summary>Once the displays are quiet, the glasses are asked for 3D (if the settings want it and they are not
    /// in it): the ask that was held back while Windows was busy.</summary>
    private void AskDepthWhenQuiet()
    {
        ui.BeginInvoke(() =>
        {
            depthTimer?.Stop();
            depthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(DisplayQuietS + 0.5) };
            depthTimer.Tick += (_, _) =>
            {
                if (!DisplaysQuiet) return; // another change came: its own timer will ask
                depthTimer?.Stop();
                if (quitting || settings == null || !State.LinkOpen || State.Steady || State.Busy) return;
                if (Store.S.Want3D && settingsState.Stereo != 1)
                {
                    Log.P("settings: the displays are quiet; asking for 3D now");
                    settings.Apply();
                }
            };
            depthTimer.Start();
        });
    }

    /// <summary>The glasses were plugged in or out, or their display came, went, or changed mode (a 3D switch
    /// re-plugs it). Then the PC's own screen is turned off or put back, if Use only the glasses says so.</summary>
    private void ScreensChanged()
    {
        if (quitting) return;
        ScreensChangedNow();
        UpdatePcScreen();
    }

    /// <summary>When the glasses' display was first seen connected but off the desktop, null while it is not.</summary>
    private double? glassesOffSince;
    private const double GlassesOffWaitS = 3.0;
    private DispatcherTimer? lookAgainTimer;

    /// <summary>The displays looked at again in [seconds] (at least 0.5), once, when Windows may say nothing.</summary>
    private void LookAgainIn(double seconds)
    {
        if (lookAgainTimer != null) return;
        lookAgainTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(seconds, 0.5)) };
        lookAgainTimer.Tick += (_, _) =>
        {
            lookAgainTimer?.Stop();
            lookAgainTimer = null;
            ScreensChanged();
        };
        lookAgainTimer.Start();
    }

    private void ScreensChangedNow()
    {
        KeepWindowsOnOwnScreen();
        List<UsbDeviceInfo> usb = UsbDevices.List();
        Glasses? found = Glasses.Detect(usb);
        // Their USB product name also names their display on some models (the XBX A01+: "xbx a01+").
        Glasses.SetUsbName(Glasses.UsbName(usb, found));
        if (!Nullable.Equals(found, glasses))
        {
            Log.P($"glasses: {found?.Name ?? "none"} (USB: {UsbDevices.Describe(usb.Where(d => d.Vendor == Glasses.Xreal || d.Vendor == Glasses.Viture))})");
            GlassesChanged(found);
        }

        List<DisplayInfo> all = Displays.List();
        // Every change to the displays, once: a log then shows what Windows did between Pocket XR's own steps.
        string described = Displays.Describe(all);
        if (described != lastDisplaysLogged)
        {
            lastDisplaysLogged = described;
            Log.P($"displays: {described}");
        }
        DisplayInfo? screen = StandIn(all) ?? Displays.Glasses(all);
        bool wasMirrored = glassesMirrored;
        glassesMirrored = screen == null && Displays.GlassesMirrored(all);
        if (glassesMirrored && !wasMirrored)
            Log.P("glasses display: Windows is duplicating another screen onto the glasses");
        // The glasses came back mirrored (their 3D and Steady modes look like a new monitor to Windows): the desktop
        // is extended onto them again, as Win+P, Extend does. At most once every 5 s, so a refusal cannot loop.
        if (glassesMirrored && standIn == null && Now - lastExtendAsked > 5 && MayChangeDisplays("extend the desktop onto the glasses"))
        {
            lastExtendAsked = Now;
            if (Displays.Extend())
            {
                all = Displays.List();
                screen = Displays.Glasses(all);
                glassesMirrored = screen == null && Displays.GlassesMirrored(all);
            }
        }
        // A floating screen is a copy of another display (Windows' Duplicate), as after the glasses' switch to
        // Ultrawide on a GPD Pocket 4 (dann1551, 9 Dec 2026): the desktop is extended again, as Win+P, Extend does,
        // rather than the screen made again, which Windows only copied again. At most once every 5 s, and not while
        // Pocket XR has this PC's screen off (Extend would turn it back on).
        if (displays != null && standIn == null && !pcScreenOff.Held && FloatingCopied(all) is DisplayInfo copied
            && Now - lastExtendAsked > 5 && MayChangeDisplays("extend the desktop onto the floating screens"))
        {
            lastExtendAsked = Now;
            Log.P($"virtual displays: {copied.GdiName} is a copy of another display (Windows is duplicating): {Displays.Describe(all)}");
            if (Displays.Extend("the floating screens"))
            {
                all = Displays.List();
                screen = StandIn(all) ?? Displays.Glasses(all);
                glassesMirrored = screen == null && Displays.GlassesMirrored(all);
            }
        }
        // The glasses' display connected but kept off the desktop by Windows (GlassesOffDesktop: "Disconnect this
        // display" in its Settings, or Win+P): put back, and Windows told to keep it so. Not at once, since Windows
        // itself takes a moment to show a display the glasses' 3D switch has just plugged in again, and at most once
        // every 5 s, so a refusal cannot loop.
        if (screen == null && glasses != null && !glassesMirrored && standIn == null && Displays.GlassesOffDesktop() is string offName)
        {
            glassesOffSince ??= Now;
            double waited = Now - glassesOffSince.Value, sinceAsked = Now - lastExtendAsked;
            if (waited >= GlassesOffWaitS && sinceAsked > 5 && MayChangeDisplays("put the glasses' display back on the desktop"))
            {
                lastExtendAsked = Now;
                Log.P($"glasses display: \"{offName}\" is plugged in but Windows keeps it off the desktop (\"Disconnect this display\" in Windows' Settings, or Win+P); putting it back");
                if (Displays.TurnGlassesOn())
                {
                    all = Displays.List();
                    screen = Displays.Glasses(all);
                    glassesMirrored = screen == null && Displays.GlassesMirrored(all);
                }
            }
            else LookAgainIn(Math.Max(2, Math.Max(GlassesOffWaitS - waited, 5 - sinceAsked)));
        }
        else glassesOffSince = null;
        if (screen == null)
        {
            if (picture != null) Log.P("glasses display: gone");
            // Glasses on USB with none of the PC's displays theirs: say what Windows has, once per change, so a log
            // shows why nothing is drawn on them (a tester's XBX A01+ on 0.4.1, whose display name was not known).
            string seen = glasses is Glasses on && !glassesMirrored
                ? $"{on.Name} on USB, but none of the PC's displays is theirs: {string.Join("; ", all.Select(d => $"{d} ({Displays.Why(d, all)})"))}"
                : "";
            State.DisplayWhy = glasses != null && !glassesMirrored
                ? (all.Count == 0 ? "Windows lists no displays." : "None of Windows' displays is the glasses': " + string.Join("; ", all.Select(d => $"{(d.Name.Length > 0 ? d.Name : d.GdiName)}, {Displays.Why(d, all)}")))
                : null;
            if (seen != lastNoDisplay)
            {
                lastNoDisplay = seen;
                if (seen.Length > 0) Log.P($"glasses display: {seen}");
            }
            picture?.Dispose();
            picture = null;
            glassesDisplay = null;
            tallModeAsked = Now - tallModeAt < TallModeSettleS;
            mirrored = null;
            State.ShowingOwnScreen = false;
            State.DisplayText = null;
            // With no glasses the floating screens cannot be seen, so they go, and Windows moves their windows back to
            // the PC's own screen. Not at once: a 3D switch takes the glasses' display away for a few seconds.
            glassesGoneSince ??= Now;
            if (displays != null) CheckGlassesStillGone(DisplayGoneGraceS);
            UpdateStatus();
            return;
        }
        glassesGoneSince = null;
        lastNoDisplay = "";
        State.DisplayWhy = null;
        if (AskTallMode(screen))
        {
            all = Displays.List();
            screen = Displays.Glasses(all) ?? screen;
        }
        framePeriod = 1.0 / Math.Max(screen.RefreshHz, 30);
        State.DisplayText = $"{screen.Width} x {screen.Height}, {Math.Round(screen.RefreshHz)} Hz";
        State.Stereo = GlassesOptics.IsSideBySide(screen.Width, screen.Height);
        if (picture != null && glassesDisplay != null && glassesDisplay == screen)
        {
            string before = FloatingShapes();
            RefreshFloating(all);
            if (!FloatingLost())
            {
                // A floating screen turned, or another size, while the glasses' display stayed put (Portrait turned
                // off, or a change in Windows' Settings): the Space is laid out again from what Windows has now. Before
                // 0.4.10 only a move of the glasses' display did this, so a tester's screen stayed tall after Portrait
                // was turned off, and wide when it was turned on again (Pierre Zammit, 0.4.9).
                string after = FloatingShapes();
                if (after != before)
                {
                    Log.P($"floating screens: Windows has them {after} now (they were {before}); the Space follows");
                    Recompute();
                    ArrangeSoon();
                }
                return;
            }
            // Floating screens went while the glasses stayed (their driver took them away): they are made again,
            // and the picture with them.
            picture.Dispose();
            picture = null;
        }
        picture?.Dispose();
        picture = null;
        glassesDisplay = screen;
        Log.P($"glasses display: {screen}");
        EnsureDisplays();
        all = Displays.List();
        RefreshFloating(all);
        // The floating screens beside this PC's screen, as they sit in the glasses, and the glasses' display out of the
        // pointer's way. Windows then says the displays changed, and this runs again with everything in place.
        if (ArrangeDisplays(all))
        {
            all = Displays.List();
            RefreshFloating(all);
            screen = Displays.Glasses(all) ?? screen;
            glassesDisplay = screen;
        }
        // With no floating screens (no virtual display driver, or a stand-in test), the PC's own screen is shown as
        // the one panel: the glasses are still a screen held still in space, and nothing has to be installed.
        mirrored = floating.Count == 0 && Displays.Own(all) is DisplayInfo own ? own : null;
        State.ShowingOwnScreen = mirrored != null;
        if (mirrored != null) Log.P($"glasses picture: no floating screens, so the PC's own screen is shown: {mirrored}");
        // 0.4.15: the glasses are this PC's only screen and there is nothing to show in them yet (no floating screens):
        // the Space is not drawn, so Windows' desktop stays on the glasses, and the virtual display driver is offered.
        // Once the driver is there (LookForDriver) the floating screens are made, one of them becomes Windows' main
        // display (ApplyMain), and the Space shows them.
        State.GlassesOnly = GlassesOnlyScreen.Is(Displays.Own(all) != null);
        GlassesOnlyScreen.Plan plan = GlassesOnlyScreen.Decide(State.GlassesOnly, floating.Count);
        // 0.4.16: the desktop on the glasses as it is needs them in 2D, even if 3D was turned on before Pocket XR
        // started; once the Space is drawn again, 3D is asked for as the settings say.
        bool flat = GlassesOnlyScreen.Needs2D(plan);
        if (flat != desktopOnGlasses)
        {
            desktopOnGlasses = flat;
            Log.P(flat ? "glasses: 2D while Windows' desktop is shown on them" : "glasses: the Space is drawn again, 3D as the settings say");
            settings?.Apply();
        }
        if (plan == GlassesOnlyScreen.Plan.LeaveDesktop)
        {
            Log.P($"glasses picture: the glasses are this PC's only screen and there are no floating screens yet, so the Space is not drawn and Windows' desktop stays on them" +
                (State.DriverReady ? "" : "; the virtual display driver is offered"));
            if (!State.DriverReady && !glassesOnlyOffered)
            {
                glassesOnlyOffered = true;
                OpenDriverHelp();
            }
            Recompute();
            UpdateStatus();
            return;
        }
        List<DisplayInfo> sources = floating.Count > 0 ? floating : mirrored != null ? new List<DisplayInfo> { mirrored } : new();
        try
        {
            picture = new Render.GlassesPicture(screen, sources, Frame);
            picture.Lost += () => ui.BeginInvoke(ScreensChanged);
            picture.ShapeChanged += () => ui.BeginInvoke(ScreensChanged);
            Log.P($"glasses picture: the Space is drawn on {screen.GdiName} at {screen.X},{screen.Y} " +
                $"({screen.Width}x{screen.Height}, {Math.Round(screen.RefreshHz)} Hz), from {sources.Count} screen{(sources.Count == 1 ? "" : "s")}: " +
                string.Join("; ", sources.Select(d => $"{d.GdiName} {d.Width}x{d.Height}")));
            pictureLoggedAt = Now;
            pictureRateLogged = false;
        }
        catch (Exception e)
        {
            Log.P($"glasses picture: could not start: {e.Message}");
            picture = null;
        }
        Recompute();
        UpdateStatus();
    }

    /// <summary>The glasses' display has been looked at for its taller mode since it appeared.</summary>
    private bool tallModeAsked;
    /// <summary>When the taller mode was last asked for. Glasses whose display or USB goes away within TallModeSettleS of
    /// that are not asked again when they come back, or a pair that drops out on the change would go round for ever.</summary>
    private double tallModeAt = double.NegativeInfinity;
    private const double TallModeSettleS = 30;

    /// <summary>
    /// VITURE's 1920 x 1200 glasses that came up in 1920 x 1080 are asked for all of their panel (GlassesPanelMode). Once
    /// each time their display appears, so a size chosen in Windows' Settings after that stays. True when it changed.
    /// </summary>
    private bool AskTallMode(DisplayInfo screen)
    {
        if (tallModeAsked || standIn != null || glasses is not Glasses g || !GlassesPanelMode.TallProducts.Contains(g.Product) || g.Family != GlassesFamily.Viture) return false;
        List<DisplayMode> offered = Displays.OfferedModes(screen.GdiName);
        string list = string.Join(", ", offered.Where(m => m.Width >= 1920).Select(m => $"{m.Width}x{m.Height}@{m.Hz}"));
        var now = new DisplayMode(screen.Width, screen.Height, (int)Math.Round(screen.RefreshHz));
        DisplayMode? better = GlassesPanelMode.Better(g, now, offered);
        if (better is DisplayMode && !MayChangeDisplays("show the glasses' full height")) return false;
        tallModeAsked = true;
        Log.P($"glasses display modes: {(list.Length > 0 ? list : "none listed at 1920 wide or more")}");
        if (better is not DisplayMode m) return false;
        tallModeAt = Now;
        int r = Displays.SetModeForNow(screen.GdiName, m);
        Log.P($"glasses display: asked for {m.Width}x{m.Height} at {m.Hz} Hz instead of {now.Width}x{now.Height} at {now.Hz} Hz: {(r == 0 ? "done" : $"refused ({r}), left as it was")}");
        return r == 0;
    }

    private DisplayInfo? StandIn(List<DisplayInfo> all)
    {
        if (standIn == null) return null;
        return all.Find(d => d.GdiName.EndsWith("DISPLAY" + standIn, StringComparison.OrdinalIgnoreCase) && !d.Primary);
    }

    /// <summary>The floating screens' names and sizes as last read, for telling a change.</summary>
    private string FloatingShapes() => floating.Count == 0 ? "none" : string.Join(", ", floating.Select(d => $"{d.GdiName} {d.Width}x{d.Height}"));

    /// <summary>Which of Windows' displays are Pocket XR's floating screens now, in their own order.</summary>
    private void RefreshFloating(List<DisplayInfo> all)
    {
        var now = new List<DisplayInfo>();
        if (displays != null)
        {
            foreach (VirtualDisplays.Screen s in displays.Screens)
            {
                DisplayInfo? d = VirtualDisplays.Find(s, all);
                if (d != null) now.Add(d);
            }
        }
        floating = now;
        State.VirtualScreens = now.Count;
    }

    private void GlassesChanged(Glasses? g)
    {
        Volatile.Write(ref lastDisplayChange, Now);
        AskDepthWhenQuiet();
        StopTracking();
        settings?.Stop();
        settings = null;
        settingsState = new SettingsControl.State();
        glasses = g;
        tallModeAsked = Now - tallModeAt < TallModeSettleS;
        State.Glasses = g;
        State.GlassesName = g?.Name;
        State.SteadyAvailable = g?.SteadyCapable ?? false;
        State.Steady = false;
        State.LinkOpen = false;
        messages?.ShowTray(g != null ? iconLit : iconIdle, g != null ? $"Pocket XR · {g.Value.Name}" : "Pocket XR");
        Recompute();
        if (g is not Glasses glassesNow)
        {
            hands?.Stop();
            return;
        }
        // Steady mode comes back on with glasses that can do it, if it was on when the user last chose (or Pocket XR
        // restarted itself in it). Until then the glasses stay in 2D.
        resumeStarted = false;
        resumingSteady = glassesNow.SteadyCapable && (resumeSteady || Store.S.SteadyOn);
        StartTracking(glassesNow);
        if (Store.S.HandsOn) hands?.Start();
        if (glassesNow.ControlLink)
        {
            var s = new SettingsControl(glassesNow, st => ui.BeginInvoke(() => SettingsStateChanged(st)));
            // Read on the settings thread: the store's value is swapped whole, never changed in place.
            // 3D only once the displays have been quiet for a while: on the Steam Deck (17 Nov 2026) the Aura dropped
            // off USB three times when 3D was asked while Windows was still adding the floating screens and moving
            // the glasses' display (as the Mac saw on 16 Nov with a mode change straight after another).
            s.Want3D = () => Store.S.Want3D && !resumingSteady && DisplaysQuiet && !desktopOnGlasses;
            s.Need2D = () => desktopOnGlasses;
            s.SteadySixDof = () => Store.S.SteadySixDof;
            s.Start();
            settings = s;
        }
    }

    private void SettingsStateChanged(SettingsControl.State st)
    {
        bool wasSteady = settingsState.Steady;
        settingsState = st;
        State.LinkOpen = st.Link;
        State.Busy = st.Busy;
        State.Steady = st.Steady;
        if (wasSteady != st.Steady)
        {
            Log.P($"Steady mode: {(st.Steady ? "on" : "off")}");
            // The row first, so the slide that brings a bigger screen in front is worked out on Steady mode's row.
            Recompute();
            ResetSteadyScroll();
        }
        // Already on (the glasses kept it): nothing to bring back.
        if (st.Steady) resumingSteady = false;
        // Steady mode was on last time (or when Pocket XR started itself again): back on, once the glasses have
        // settled. Until then the glasses are left in 2D (Want3D says no): a switch to 3D and straight on to Steady mode
        // was too much for the Aura on the Mac (16 Nov 2026: it answered 5001 three times, then dropped off USB).
        if (st.Link && !st.Busy && !st.Steady && resumingSteady && !resumeStarted)
        {
            resumeStarted = true;
            Log.P(resumeSteady ? "Steady mode: coming back on after the restart, once the glasses have settled"
                : "Steady mode: it was on last time, so it comes back on once the glasses have settled");
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                resumingSteady = false;
                if (!quitting) SetSteady(true);
            };
            later.Start();
        }
        UpdateStatus();
        State.Notify();
    }

    private void StartTracking(Glasses g)
    {
        bool useHid = !g.NetworkImu && g.HidImu && Store.S.HidTracking;
        // "Use the glasses' buttons": nothing is opened on the glasses until it is turned off.
        if (useHid && State.GlassesButtons)
        {
            Log.P($"head tracking: paused, the glasses' own buttons are in use ({g.Name})");
            return;
        }
        if (g.IsLumaUltra)
        {
            var poses = new HeadFusion(g.Axes);
            fusion = poses;
            headPose = new HeadPose(poses);
            SetScrollRange();
            poseReader = new PoseReader(q => poses.ReportPose(q));
            poseReader.Start();
            return;
        }
        if (!g.NetworkImu && !useHid)
        {
            Log.P(g.HidImu
                ? $"head tracking: {g.Name} uses USB HID, which is an experimental switch in Settings; the screens are shown flat"
                : $"head tracking: none on a PC for {g.Name}; the screens are shown flat");
            return;
        }
        zeroKey = GyroZeroFile.Key(g.Vendor, g.Product);
        Vec3? saved = GyroZeroFile.Load(zeroKey, GyroZeroFile.DefaultPath);
        var f = new HeadFusion(g.Axes, saved, airFamily: g.Family == GlassesFamily.Air);
        f.SetTrim(Store.S.DriftTrimDegMin);
        Log.P($"drift: {(saved is Vec3 z ? $"this model's saved zero in use, {GyroZeroFile.Words(z)}" : "no zero saved for these glasses")}, trim {TrimWords(Store.S.DriftTrimDegMin)}");
        fusion = f;
        headPose = new HeadPose(f);
        SetScrollRange();
        // Every report also goes to the taps, while that switch is on (read on the reader's thread).
        void Report(ImuSample s)
        {
            f.Report(s);
            taps?.Feed(s);
        }
        if (useHid)
        {
            var r = new HidImuReader(g, Report, n => ui.BeginInvoke(() => ButtonPressed(n)), () => taps?.Button());
            r.Start();
            hidImu = r;
        }
        else
        {
            var r = new ImuReader(Report);
            r.Start();
            imu = r;
        }
    }

    // MARK: drift (the hold-still calibration and the trim, as on the Steam Deck)

    /// <summary>The glasses' key in GyroZeroFile; null while the head tracking has no gyro of its own to calibrate.</summary>
    private string? zeroKey;
    /// <summary>A calibration asked for: when measuring starts, and when it gives up.</summary>
    private (double From, double Until)? calibration;
    private bool calibrationMeasuring;
    /// <summary>The seconds last shown on the countdown to it.</summary>
    private int calibrationCount;
    /// <summary>Time to take the glasses off and lay them down (the button may only be seen in the glasses), and how
    /// long it goes on trying for four still seconds after that.</summary>
    private const double LayDownS = 8, CalibrateTryS = 30;

    private static string TrimWords(double left) => left.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " deg/min (left positive)";

    public void CalibrateDrift()
    {
        if (fusion == null || zeroKey == null || calibration != null) return;
        calibration = (Now + LayDownS, Now + LayDownS + CalibrateTryS);
        calibrationMeasuring = false;
        State.Calibrating = true;
        calibrationCount = 0;
        taps?.Rest();
        Log.P($"drift: calibration asked for, sounds at {Store.S.SoundVolume * 100:0}%");
        // Opened now, so that no note is lost to an output that has to wake up first.
        Chime.Open(Store.S.SoundVolume, Store.S.SoundEverywhere, LayDownS + CalibrateTryS + 10);
        CountDown(calibration.Value.From);
    }

    /// <summary>Shows the seconds left to lay the glasses down, with a tick for each of the last three: whoever has no
    /// other screen can only hear it by then.</summary>
    private void CountDown(double from)
    {
        int left = Tones.SecondsLeft(from, Now);
        if (left == calibrationCount || left == 0) return;
        calibrationCount = left;
        State.CalibrationNote = $"Lay the glasses down now, somewhere they can't move. Measuring in {left}.";
        if (left <= 3) Chime.Play(Tones.Tick, Store.S.SoundVolume, Store.S.SoundEverywhere);
        State.Notify();
    }

    /// <summary>Moves a calibration on (from Tick): waits, measures, and measures again if the glasses moved.</summary>
    private void CalibrateStep()
    {
        if (calibration is not (double from, double until) || fusion is not HeadFusion f || zeroKey == null) return;
        if (Now < from)
        {
            CountDown(from);
            return;
        }
        if (!calibrationMeasuring)
        {
            calibrationMeasuring = true;
            f.StartCalibration();
            State.CalibrationNote = "Measuring. Leave them still.";
            return;
        }
        if (f.TakeCalibration() is GyroCalibration done)
        {
            Log.P($"drift: calibration {(done.Ok ? "taken" : "not taken, the glasses moved")}: read {GyroZeroFile.Words(done.Mean)}, spread {done.SpreadDeg:0.000} deg/s");
            if (done.Ok)
            {
                bool kept = GyroZeroFile.Save(zeroKey, done.Mean, GyroZeroFile.DefaultPath);
                if (!kept) Log.P("drift: the zero could not be saved; it is used until Pocket XR closes");
                Chime.Play(Tones.Worked, Store.S.SoundVolume, Store.S.SoundEverywhere);
                EndCalibration($"Calibrated at {DateTime.Now:t}{(kept ? "" : ", for this session only")}.");
                return;
            }
            if (Now < until) f.StartCalibration();
        }
        if (Now >= until)
        {
            Log.P("drift: calibration given up");
            Chime.Play(Tones.Failed, Store.S.SoundVolume, Store.S.SoundEverywhere);
            EndCalibration(State.TrackingOn ? "The glasses kept moving, so nothing was changed. Try again on a firm table."
                : "No head tracking reports came, so nothing was changed.");
        }
    }

    private DispatcherTimer? soundTimer;

    /// <summary>The sounds' volume was changed: the two notes are played once it has been still for a moment.</summary>
    private void PlaySoundSoon()
    {
        soundTimer?.Stop();
        soundTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.35) };
        soundTimer.Tick += (_, _) =>
        {
            soundTimer?.Stop();
            if (!quitting && calibration == null) Chime.Play(Tones.Worked, Store.S.SoundVolume, Store.S.SoundEverywhere);
        };
        soundTimer.Start();
    }

    private void EndCalibration(string? note)
    {
        calibration = null;
        calibrationMeasuring = false;
        State.Calibrating = false;
        State.CalibrationNote = note;
        taps?.RestOver();
        Chime.Close();
    }

    /// <summary>Taps on the glasses (GlassesTaps), made while the switch is on; null while it is off.</summary>
    private volatile GlassesTaps? taps;

    private void SetTaps(bool on)
    {
        taps = on ? new GlassesTaps(n => ui.BeginInvoke(() => Tapped(n)), line => Log.P(line), Store.S.TapSensitivity) : null;
        Log.P($"taps on the glasses: {(on ? $"on, sensitivity {Store.S.TapSensitivity}%" : "off")}");
    }

    /// <summary>Two taps recentre; three go to the next layout (the closest to the Steam Deck's "switch view": the
    /// layout is the one view change every model has, and Ctrl+Alt+L does the same).</summary>
    private void Tapped(int n)
    {
        if (quitting) return;
        Log.P($"taps on the glasses: {n}, {(n == 2 ? "recentre" : "next layout")}");
        if (n == 2) Recentre();
        else if (n == 3) Adjust(SpaceAdjust.NextLayout);
    }

    /// <summary>A press of one of the XBX's own buttons (1 Menu, 2 +, 3 -): the job Settings gives it.</summary>
    private void ButtonPressed(int button)
    {
        if (quitting) return;
        ButtonJob job = Store.S.JobOf(button);
        Log.P($"glasses button {button} pressed: {job.Title().ToLowerInvariant()}");
        switch (job)
        {
            case ButtonJob.Recentre: Recentre(); break;
            case ButtonJob.NextLayout: Adjust(SpaceAdjust.NextLayout); break;
            case ButtonJob.Brighter or ButtonJob.Dimmer:
                Store.Update(s => s.Brightness = GlassesButtons.Stepped(s.Brightness, job == ButtonJob.Brighter));
                break;
        }
    }

    /// <summary>The last "no display is theirs" line logged, so it is said once per change.</summary>
    private string lastNoDisplay = "";
    /// <summary>When the picture's line was last logged; whether its first frame rate has been.</summary>
    private double? pictureLoggedAt;
    private bool pictureRateLogged;

    private void StopTracking()
    {
        imu?.Stop();
        imu = null;
        hidImu?.Stop();
        hidImu = null;
        poseReader?.Stop();
        poseReader = null;
        fusion = null;
        headPose = null;
        zeroKey = null;
        if (calibration != null) Chime.Play(Tones.Failed, Store.S.SoundVolume, Store.S.SoundEverywhere);
        EndCalibration(calibration != null ? "The glasses disconnected, so nothing was changed." : null);
        State.TrackingOn = false;
        State.ImuHz = 0;
    }

    /// <summary>Removes the floating screens once the glasses' display has stayed away long enough: 8 s when the
    /// glasses are unplugged, 25 s while they are still on USB or changing mode.</summary>
    private void CheckGlassesStillGone(double delay)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(delay) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (quitting || displays == null || glassesGoneSince is not double since) return;
            List<DisplayInfo> all = Displays.List();
            if ((StandIn(all) ?? Displays.Glasses(all)) != null) return;
            double gone = Now - since;
            bool pluggedIn = Glasses.Detect(UsbDevices.List()) != null;
            bool changingMode = State.Busy || Now - modeAskedAt < 45;
            double limit = pluggedIn || changingMode ? 25.0 : DisplayGoneGraceS;
            if (gone < limit - 0.2)
            {
                CheckGlassesStillGone(Math.Min(2, limit - gone));
                return;
            }
            Log.P($"virtual displays: removed, the glasses' display has been gone {(int)gone} s");
            RemoveDisplays();
        };
        t.Start();
    }

    private void RemoveDisplays()
    {
        // The PC's own screen first: the floating screens may be the only ones on.
        RestorePcScreen("the floating screens are going");
        displays?.Dispose();
        displays = null;
        floating = new();
        State.VirtualScreens = 0;
        State.Capturing = 0;
    }

    /// <summary>The driver's limit on displays, for the pickers (none offers more than it makes).</summary>
    private void DriverFound(VirtualDisplays.DriverInfo? driver)
    {
        State.DriverName = driver?.Name;
        State.DriverLimit = driver?.MaxScreens;
    }

    /// <summary>The floating screens, made when the glasses' display is there. Unlike the Mac, Windows lets them be
    /// added and removed while Pocket XR runs, so a change of the screen count needs no restart. At most what the
    /// driver makes: fewer than asked are made when its known limit is lower, or when it refuses one part way (a
    /// SudoVDA shared with an Apollo, whose screens count towards its limit too); the log says why.</summary>
    private void EnsureDisplays()
    {
        if (standIn != null || !State.DriverReady) return;
        int asked = Store.S.Screens;
        int wanted = ScreenCount.ToMake(asked, State.DriverLimit);
        bool readability = Store.S.Readability;
        // Readability: 1440 x 810, or the nearest 16:9 size the driver offers; else 1920 x 1080 (ScreenLook).
        var sizes = ScreenLook.FloatingSizes(readability);
        if (displays != null && madeForCount == wanted && madeForReadability == readability)
        {
            ApplyTextSize();
            return;
        }
        if (ScreenCount.LimitWords(asked, State.DriverLimit, State.DriverName) is string limit) Log.P(limit);
        if (displays != null) RestorePcScreen("the floating screens are made again");
        displays?.Dispose();
        madeForReadability = readability;
        madeForCount = wanted;
        var size = sizes[0];
        displays = VirtualDisplays.Make(wanted, size.Width, size.Height, 60, out string why, keepSome: true);
        if (displays == null)
        {
            Log.P($"virtual displays: not made: {why}");
            State.DriverWhy = why;
            return;
        }
        if (displays.Screens.Count < wanted)
            Log.P($"virtual displays: {displays.Screens.Count} of {wanted} made, the rest refused ({why}); kept, not asked again until the count changes");
        // Windows takes a moment to bring a new display up.
        for (int i = 0; i < 20; i++)
        {
            List<DisplayInfo> all = Displays.List();
            RefreshFloating(all);
            if (floating.Count == displays.Screens.Count) break;
            Thread.Sleep(100);
        }
        // Each display at the first wanted size its driver offers (Parsec's list has no 1440 x 810), set if Windows
        // brought it back at a size it remembered.
        bool changed = false;
        foreach (DisplayInfo d in floating.ToList())
        {
            var offered = Displays.Modes(d.GdiName);
            var pick = sizes.FirstOrDefault(s => offered.Contains(s));
            if (pick == default) pick = sizes[0];
            if (readability)
                Log.P($"virtual displays: {d.GdiName} offers {string.Join(", ", sizes.Select(s => $"{s.Width}x{s.Height} {(offered.Contains(s) ? "yes" : "no")}"))}");
            if (d.Width == pick.Width && d.Height == pick.Height) continue;
            int r = Displays.SetMode(d.GdiName, pick.Width, pick.Height, 60);
            changed = true;
            Log.P($"virtual displays: {d.GdiName} came at {d.Width}x{d.Height}: set to {pick.Width}x{pick.Height} ({(r == 0 ? "done" : $"refused, {r}")})");
        }
        if (changed)
        {
            Thread.Sleep(300);
            RefreshFloating(Displays.List());
        }
        // Readability's width follows the size made: about 42 screen pixels a degree, as 1440 across 34 degrees.
        if (readability && floating.Count > 0 && Store.S.ReadabilityBeforeWidthDeg != null)
        {
            double width = ReadabilityMode.WidthFor(floating[0].Width);
            if (Math.Abs(Store.S.WidthDeg - width) > 0.05)
            {
                Log.P($"readability: the screen is {floating[0].Width}x{floating[0].Height}, so {width:0.#}° wide (about {ReadabilityMode.PixelsPerDegree:0} pixels a degree)");
                Store.Update(s => s.WidthDeg = width);
            }
        }
        ApplyTextSize();
        ApplyPortrait();
        Log.P($"virtual displays: {floating.Count} of {wanted} are on the desktop, " +
            string.Join(", ", floating.Select(d => $"{d.GdiName} {d.Width}x{d.Height} at {Displays.Scale(d.GdiName)?.Percent.ToString() ?? "?"}%")));
        // New floating screens are never main by themselves: the one chosen in Settings is made so.
        ApplyMain("the floating screens were made");
    }

    /// <summary>Whether the floating screens were made for Readability (its sizes) or not (1920 x 1080).</summary>
    private bool madeForReadability;
    /// <summary>How many floating screens were asked of the driver when the current ones were made.</summary>
    private int madeForCount;

    /// <summary>
    /// Text size: each floating screen shown at Windows' scale for it (100, 125 or 150 percent; 100 with Readability
    /// on), so text is larger at the same width as seen and every pixel is still there. Logged when it changes.
    /// </summary>
    /// <summary>
    /// Each floating screen turned to portrait (1080 x 1920) or upright, as Settings say (for code, asked by a tester).
    /// Windows turns the display (its Orientation setting); the Space then shows it as tall as it is, and the capture's
    /// quarter turn is undone as for the Steam Deck's own turned panel. Logged when it changes.
    /// </summary>
    private bool ApplyPortrait()
    {
        bool turned = false;
        for (int i = 0; i < floating.Count; i++)
        {
            DisplayInfo d = floating[i];
            bool want = Store.S.IsPortrait(i);
            if (Displays.IsPortrait(d.GdiName) == want) continue;
            int r = Displays.SetPortrait(d.GdiName, want);
            turned |= r == 0;
            Log.P($"floating screen {i + 1}: {d.GdiName} {(want ? "turned to portrait" : "upright again")}: {(r == 0 ? "done" : $"refused, {r}")}");
        }
        return turned;
    }

    /// <summary>When Pocket XR last asked Windows for another main display: Windows' answer is not read back as the
    /// user's own choice for a few seconds after.</summary>
    private double mainAskedAt = double.NegativeInfinity;

    /// <summary>
    /// Makes the display chosen in Settings (MainDisplay: this PC's screen or a floating screen) Windows' main one, if
    /// it is not already. A floating screen that is not there (fewer screens now) leaves this PC's screen main.
    /// </summary>
    private void ApplyMain(string why)
    {
        if (standIn != null) return;
        List<DisplayInfo> all = Displays.List();
        RefreshFloating(all);
        DisplayInfo? own = Displays.Own(all);
        int choice = Store.S.MainScreen;
        int index = MainDisplay.FloatingIndex(choice, floating.Count);
        // 0.4.15: with the glasses as the only screen, a floating screen is always main (the first unless another is
        // chosen): the glasses' own display is under the Space, so the desktop and taskbar must be on one shown in it.
        if (own == null)
        {
            if (floating.Count == 0) return;
            if (index < 0) index = 0;
        }
        DisplayInfo target = index >= 0 ? floating[index] : own!;
        string what = index >= 0 ? MainDisplay.Title(index + 1) : MainDisplay.Title(MainDisplay.ThisPc)
            + (choice != MainDisplay.ThisPc ? $" (floating screen {choice} is not there)" : "");
        DisplayInfo? now = Displays.MainOf(all);
        if (now != null && string.Equals(now.GdiName, target.GdiName, StringComparison.OrdinalIgnoreCase))
        {
            if (why == ChosenInSettings) Log.P($"main display: {what}, {target.GdiName}: it is already");
            return;
        }
        if (why != ChosenInSettings && !MayChangeDisplays($"make {target.GdiName} the main display")) return;
        mainAskedAt = Now;
        bool ok = Displays.MakeMain(target.GdiName);
        Log.P($"main display: {what}, {target.GdiName}, {why} (was {now?.GdiName ?? "none"}): {(ok ? "done" : "not done")}");
    }

    private const string ChosenInSettings = "chosen in Settings";

    /// <summary>
    /// Settings show the main display Windows has: one chosen in Windows' own Settings is taken as the choice, rather
    /// than changed back. Only once the displays have been quiet, and not just after Pocket XR asked for one.
    /// </summary>
    private void ReadMainFromWindows()
    {
        if (standIn != null || picture == null || displays == null || floating.Count == 0 || floating.Count < displays.Screens.Count) return;
        if (!DisplaysQuiet || Now - mainAskedAt < 6) return;
        List<DisplayInfo> all = Displays.List();
        int mainFloating = floating.FindIndex(f => all.Exists(d => d.Primary && string.Equals(d.GdiName, f.GdiName, StringComparison.OrdinalIgnoreCase)));
        bool ownMain = Displays.Own(all)?.Primary ?? false;
        if (MainDisplay.ChoiceNow(mainFloating, ownMain) is not int choice || choice == Store.S.MainScreen) return;
        Log.P($"main display: Windows has {MainDisplay.Title(choice)} as main now (chosen outside Pocket XR); Settings show it");
        mainReadBack = choice;
        Store.Update(s => s.MainScreen = choice);
    }

    /// <summary>A choice read back from Windows (ReadMainFromWindows): Windows has it already, so it is not asked for.</summary>
    private int? mainReadBack;

    private void ApplyTextSize()
    {
        int scale = ScreenLook.Scale(Store.S.Readability, Store.S.TextScale);
        foreach (DisplayInfo d in floating)
        {
            int? now = Displays.Scale(d.GdiName)?.Percent;
            if (now == scale) continue;
            int? got = Displays.SetScale(d.GdiName, scale);
            Log.P($"text size: {d.GdiName} {d.Width}x{d.Height} from {now?.ToString() ?? "?"}% to {scale}%: {(got == scale ? "done" : $"Windows has {got?.ToString() ?? "?"}%")}");
        }
    }

    // MARK: settings

    private void SettingsChanged(SpaceSettings old, SpaceSettings now)
    {
        if (quitting) return;
        // Screens moved by hand belong to the layout they were moved in: another layout starts tidy. (A saved
        // arrangement brings its own moves with its layout, and those are kept.)
        if (old.Layout != now.Layout && now.ScreensMoved && old.ScreenYawDeg.SequenceEqual(now.ScreenYawDeg) && old.ScreenPitchDeg.SequenceEqual(now.ScreenPitchDeg))
        {
            ResetScreenMoves();
            return;
        }
        if (old.Readability != now.Readability)
        {
            // Logged with what it changed: before and after.
            Log.P(now.Readability
                ? $"readability: on: {ReadabilityMode.Line(old)} -> {ReadabilityMode.Line(now)}, screen {ReadabilityMode.Width}x{ReadabilityMode.Height} if the driver offers it"
                : $"readability: off: {ReadabilityMode.Line(old)} -> {ReadabilityMode.Line(now)}, screens 1920x1080 at {ScreenLook.Title(now.TextScale)}");
        }
        if (old.TextScale != now.TextScale)
        {
            Log.P($"text size: {ScreenLook.Title(old.TextScale)} -> {ScreenLook.Title(now.TextScale)}" +
                (now.Readability ? " (Readability is on: it keeps its own size until it is turned off)" : ""));
            ApplyTextSize();
            phoneHost?.ScreensLookChanged();
        }
        if ((old.Screens != now.Screens || old.Readability != now.Readability) && glassesDisplay != null && standIn == null)
        {
            Log.P($"screens: {now.Screens}");
            picture?.Dispose();
            picture = null;
            glassesDisplay = null;
            ScreensChanged();
        }
        if (old.DriftTrimDegMin != now.DriftTrimDegMin) fusion?.SetTrim(now.DriftTrimDegMin);
        Recompute();
        // The pointer crosses between the floating screens the way they now look (not while one is being dragged
        // about: Windows takes a moment to move displays, so it waits until the screens have been still).
        if (floating.Count > 0 && (old.Layout != now.Layout || !old.ScreenYawDeg.SequenceEqual(now.ScreenYawDeg)
            || !old.ScreenPitchDeg.SequenceEqual(now.ScreenPitchDeg))) ArrangeSoon();
        if (old.Want3D != now.Want3D)
        {
            Log.P($"3D side by side: {(now.Want3D ? "on" : "off")}");
            modeAskedAt = Now;
            settings?.Apply();
        }
        if (old.GlassesOnlyPcOff != now.GlassesOnlyPcOff)
        {
            Log.P($"use only the glasses (turn off this PC's screen): {(now.GlassesOnlyPcOff ? "on" : "off")}");
            UpdatePcScreen();
        }
        if (old.Shortcuts != now.Shortcuts) RegisterShortcuts();
        if (old.LaunchAtLogin != now.LaunchAtLogin) SignIn.Set(now.LaunchAtLogin);
        if (old.Taps != now.Taps) SetTaps(now.Taps);
        if (old.SoundVolume != now.SoundVolume || old.SoundEverywhere != now.SoundEverywhere) PlaySoundSoon();
        if (old.PcSide != now.PcSide)
        {
            Log.P($"this PC's screen: {now.PcSide.Title().ToLowerInvariant()} of the floating screens");
            if (ArrangeDisplays(Displays.List())) ScreensChanged();
        }
        if (old.PortraitScreens != now.PortraitScreens)
        {
            Log.P($"portrait screens: {string.Join(", ", Enumerable.Range(0, ScreenCount.Max).Where(now.IsPortrait).Select(i => i + 1).DefaultIfEmpty(0).Select(n => n == 0 ? "none" : n.ToString()))}");
            if (ApplyPortrait())
            {
                // The turned screens read back now, not only when Windows says the displays changed: the Space is laid
                // out with their new shape, and the floating screens placed again for it.
                RefreshFloating(Displays.List());
                Recompute();
                ArrangeSoon();
            }
        }
        if (old.MainScreen != now.MainScreen)
        {
            if (mainReadBack == now.MainScreen) mainReadBack = null;
            else
            {
                mainReadBack = null;
                Log.P($"main display: {MainDisplay.Title(now.MainScreen)}");
                ApplyMain(ChosenInSettings);
            }
        }
        if (old.TapSensitivity != now.TapSensitivity && taps is GlassesTaps tp)
        {
            tp.SetSensitivity(now.TapSensitivity);
            Log.P($"taps on the glasses: sensitivity {tp.Sensitivity}%: a tap is a jolt of {tp.TapGNow:0.00} g with a {tp.JerkGNow:0.00} g jump in 3 ms");
        }
        if (old.PhoneStreamsPc != now.PhoneStreamsPc)
        {
            if (now.PhoneStreamsPc) StartPhone();
            else StopPhone();
        }
        if (old.HidTracking != now.HidTracking && glasses is Glasses g && !g.NetworkImu)
        {
            Log.P($"head tracking over USB HID: {(now.HidTracking ? "on" : "off")}");
            StopTracking();
            StartTracking(g);
        }
        State.Notify();
    }

    /// <summary>
    /// Some floating screens are gone from the desktop though the glasses are still there. Then they are let go, to be
    /// made again: at most 3 times in 2 minutes, so a driver that keeps refusing cannot loop.
    /// </summary>
    private bool FloatingLost()
    {
        if (displays == null || floating.Count >= displays.Screens.Count) return false;
        for (int look = 0; look < 6 && floating.Count < displays.Screens.Count; look++)
        {
            Thread.Sleep(250);
            RefreshFloating(Displays.List());
        }
        if (floating.Count >= displays.Screens.Count) return false;
        remakes.RemoveAll(t => Now - t > 120);
        if (remakes.Count >= 3)
        {
            Log.P($"virtual displays: {displays.Screens.Count - floating.Count} gone again; not made again (3 times in 2 minutes already)");
            return false;
        }
        remakes.Add(Now);
        Log.P($"virtual displays: {displays.Screens.Count - floating.Count} of {displays.Screens.Count} went from the desktop; making them again");
        RemoveDisplays();
        return true;
    }

    private readonly List<double> remakes = new();

    /// <summary>The first floating screen that is a copy of another display (Displays.Copied), or null.</summary>
    private DisplayInfo? FloatingCopied(List<DisplayInfo> all)
    {
        if (displays == null) return null;
        foreach (VirtualDisplays.Screen s in displays.Screens)
            if (VirtualDisplays.Find(s, all) is DisplayInfo d && Displays.Copied(all, d)) return d;
        return null;
    }

    /// <summary>
    /// Places the floating screens to the right of this PC's screen, laid out as they sit in the glasses, and the
    /// glasses' own display to the left of this PC's screen, away from them. True when anything moved. Not in
    /// Steady mode, where the screens are one flat row on the glasses' own canvas.
    /// </summary>
    private bool ArrangeDisplays(List<DisplayInfo> all)
    {
        if (floating.Count == 0 || standIn != null || Displays.Own(all) is not DisplayInfo own) return false;
        Recompute();
        PanelPlacement[] panels;
        lock (frameGate) panels = placements;
        var sizes = floating.Select(d => (Width: d.Width, Height: d.Height)).ToList();
        (int X, int Y)[] origins = DisplayGrid.Origins(State.Steady ? Array.Empty<PanelPlacement>() : panels, sizes);
        DisplayInfo? glasses = Displays.Glasses(all);
        PcSide side = Store.S.PcSide;
        if (Displays.WithMain(all, Displays.Places(own, glasses, floating, origins, side), Displays.MainOf(all)?.GdiName)
            .TrueForAll(p => p.Display.X == p.X && p.Display.Y == p.Y)) return false;
        if (!MayChangeDisplays("place the floating screens")) return false;
        Displays.Arrange(all, own, glasses, floating, origins, side);
        return true;
    }

    /// <summary>The layout changed: the floating screens are placed again once it has been still for a moment.</summary>
    private void ArrangeSoon()
    {
        arrangeTimer?.Stop();
        arrangeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.6) };
        arrangeTimer.Tick += (_, _) =>
        {
            arrangeTimer?.Stop();
            if (!quitting && ArrangeDisplays(Displays.List())) ScreensChanged();
        };
        arrangeTimer.Start();
    }

    /// <summary>Works out the screens' places and how a frame is drawn, from the settings and the glasses.</summary>
    private void Recompute()
    {
        SpaceSettings s = Store.S;
        List<DisplayInfo> shownScreens = floating.Count > 0 ? floating : mirrored != null ? new List<DisplayInfo> { mirrored } : new();
        int count = shownScreens.Count > 0 ? shownScreens.Count : s.Screens;
        var aspects = new List<double>();
        for (int i = 0; i < count; i++)
            aspects.Add(i < shownScreens.Count ? (double)shownScreens[i].Width / Math.Max(shownScreens[i].Height, 1) : 16.0 / 9);
        double fov = glassesDisplay != null ? GlassesOptics.FovYDeg(glasses, glassesDisplay.Width, glassesDisplay.Height) : GlassesOptics.FovYDeg(glasses);
        double wholeAspect = glassesDisplay != null ? (double)glassesDisplay.Width / Math.Max(glassesDisplay.Height, 1) : 16.0 / 9;
        PanelPlacement[] placed;
        if (State.Steady)
        {
            // The glasses hold one flat picture themselves, the whole display as one wide canvas. The screens are laid
            // in a row that fills it, drawn once, through a narrow lens so they stay near flat.
            fov = 12;
            // Bigger and smaller in Steady mode: the row drawn larger or smaller on the glasses' picture.
            placed = SpaceLayout.SteadyRow(aspects, fov, wholeAspect, s.SteadyZoom, s.SteadyGapDeg, s.SteadyBigger, s.SteadyOtherShare);
        }
        else
        {
            placed = SpaceLayout.Arrange(s.Layout, aspects, s.WidthDeg, s.Distance, s.Curve);
            // Moved by hand: the whole Space turned about the head.
            for (int i = 0; i < placed.Length; i++)
            {
                placed[i].YawDeg += s.OffsetYawDeg + (i < s.ScreenYawDeg.Count ? s.ScreenYawDeg[i] : 0);
                placed[i].PitchDeg += s.OffsetPitchDeg + (i < s.ScreenPitchDeg.Count ? s.ScreenPitchDeg[i] : 0);
            }
        }
        var o = new Render.RenderOptions
        {
            FovYDeg = fov, Ipd = s.IpdMm / 1000, Brightness = s.Brightness, Glow = s.Glow, GlowColor = s.GlowColor.Color(),
            EdgeFadeAmount = State.Steady ? 0 : s.EdgeFadeAmount, Mono = State.Steady, Focused = pointerScreen,
            WindowDepth = s.WindowDepth ? s.WindowDepthAmount : 0,
        };
        lock (frameGate)
        {
            placements = placed;
            trackingOptions = new TrackingOptions(s);
            renderOptions = o;
            frameSteady = State.Steady;
            frameHeadScroll = s.HeadScroll && s.HeadTracking;
        }
        State.Panels = placed.ToArray();
        State.ViewFovYDeg = fov;
        State.ViewAspect = !State.Steady && wholeAspect >= 3.2 ? wholeAspect / 2 : wholeAspect;
        SetScrollRange();
        State.Notify();
    }

    /// <summary>Head scroll slides the row no further than its first and last screens.</summary>
    private void SetScrollRange()
    {
        PanelPlacement[] p = placements;
        if (p.Length > 0) headPose?.SetScrollRange(p[0].YawDeg, p[^1].YawDeg);
    }

    /// <summary>
    /// Head scroll in Steady mode starts from "looking at the middle" again: the row's middle in front, or the bigger
    /// screen when one is (Bigger screen in Settings).
    /// </summary>
    private void ResetSteadyScroll()
    {
        double front = State.Steady ? SpaceLayout.SteadyFrontSlideDeg(placements, Store.S.SteadyBigger) : 0;
        steadyRow.Reset(front);
        headPose?.Recentre(0, false);
    }

    // MARK: drawing

    /// <summary>What the next frame shows. Called on the render thread, as late as possible before each frame.</summary>
    private (Quat Head, PanelPlacement[] Panels, Render.RenderOptions Options) Frame()
    {
        PanelPlacement[] shown;
        TrackingOptions options;
        Render.RenderOptions render;
        bool steady, headScroll;
        lock (frameGate)
        {
            shown = (PanelPlacement[])placements.Clone();
            options = trackingOptions;
            render = renderOptions;
            steady = frameSteady;
            headScroll = frameHeadScroll;
        }
        Quat head = Quat.Identity;
        HeadPose? pose = headPose;
        // In Steady mode the glasses hold the picture, so the app draws it fixed to the display.
        if (!steady && pose != null)
        {
            head = pose.DrawPose(Now, framePeriod, options);
            double scroll = pose.ScrollYawDeg;
            if (scroll != 0)
                for (int i = 0; i < shown.Length; i++) shown[i].YawDeg += scroll;
        }
        else if (steady && shown.Length > 1)
        {
            // Steady mode: the glasses hold the canvas, and the row slides along it, by hand (Ctrl+Alt and the pointer,
            // the shortcuts) and with Head scroll. For Head scroll the app still knows which way the head has turned
            // since Steady mode came on (or the last Recentre): the turn itself, not the turn from Smooth Follow's
            // anchor (see SteadyScroll). The pose is worked out only to read the turn from it.
            double now = Now;
            double dt = steadyStepAt is double at ? Math.Clamp(now - at, 0, HeadScroll.MaxStepS) : 0;
            steadyStepAt = now;
            bool scrolling = headScroll && pose != null;
            double yaw = 0, pitch = 0;
            if (scrolling)
            {
                pose!.DrawPose(now, framePeriod, options);
                (yaw, pitch) = pose.HeadYawPitchDeg;
            }
            double low = Math.Min(shown[0].YawDeg, shown[^1].YawDeg), high = Math.Max(shown[0].YawDeg, shown[^1].YawDeg);
            double slide = steadyRow.Step(yaw, pitch, dt, low, high, scrolling);
            if (slide != 0)
                for (int i = 0; i < shown.Length; i++) shown[i].YawDeg += slide;
        }
        else
        {
            steadyStepAt = null;
        }
        return (head, shown, render);
    }

    // MARK: the pointer, and what the windows show

    /// <summary>Four times a second: where the pointer is, what the status says.</summary>
    private void Tick()
    {
        if (quitting) return;
        ticks++;
        // Win+Shift+S: its still overlay on the glasses' display is hidden, so the glasses keep showing the Space and a
        // snip on a floating screen can be seen (SnipOverlay).
        if (picture != null && glassesDisplay is DisplayInfo onGlasses && SnipOverlay.HideOn(onGlasses) > 0)
            Log.P($"snipping: Windows' overlay on the glasses' display hidden, so the Space stays live while you snip");
        // The Space's frame rate in the log once a minute while it is drawn (and at 10 s, to see it start).
        if (picture != null && glassesDisplay is DisplayInfo gd && pictureLoggedAt is double at
            && (Now - at > 60 || (Now - at > 10 && !pictureRateLogged)))
        {
            pictureRateLogged = true;
            pictureLoggedAt = Now;
            string drift = fusion is HeadFusion df && zeroKey != null
                ? $", heading {State.YawDeg:0.0}, zero {(df.Calibrated ? "calibrated" : df.BiasReady ? "learnt" : "not learnt")} {GyroZeroFile.Words(df.GyroZero)}, trim {TrimWords(Store.S.DriftTrimDegMin)}" : "";
            Log.P($"glasses picture: {Math.Round(State.Fps)} fps on {gd.GdiName}, {floating.Count} floating screens, tracking {(State.TrackingOn ? $"on, {State.ImuHz} reports a second" : "off")}{drift}");
        }
        // Glasses plugged in or out: asked of Windows once a second (a display change is told at once).
        if (ticks % 4 == 0)
        {
            Glasses? found = Glasses.Detect(UsbDevices.List());
            if (!Nullable.Equals(found, glasses)) ScreensChanged();
        }
        if (ticks % 8 == 0) ReadMainFromWindows();
        LookForDriver();
        FencePointer();
        TrackPointer();
        if (ticks % 4 == 2) SweepWindows();
        CalibrateStep();
        PublishDisplayTiles();
        UpdateEdgeHint();
        int breakMinutes = Store.S.BreakMinutes;
        if (breaks.Tick(Now, picture != null, breakMinutes))
        {
            (string title, string line) = BreakReminder.Words(breakMinutes);
            Log.P($"break reminder: {breakMinutes} minutes of wearing the glasses");
            ShowNote(title, line, BreakReminder.ShowSeconds);
        }
        State.Fps = picture?.Fps ?? 0;
        State.Capturing = picture?.Capturing ?? 0;
        if (headPose is HeadPose pose && fusion is HeadFusion f)
        {
            int hz = pose.ReportsPerSecond;
            State.ImuHz = hz;
            State.TrackingOn = hz > 0;
            State.BiasReady = f.BiasReady;
            State.Calibrated = f.Calibrated;
            if (picture == null) pose.DrawPose(Now, framePeriod, trackingOptions); // keeps the readings alive with no picture
            (State.YawDeg, State.PitchDeg) = pose.YawPitchDeg;
            State.HeadNow = () => pose.HeadAnglesDeg;
        }
        else
        {
            State.TrackingOn = false;
            State.ImuHz = 0;
            State.HeadNow = null;
        }
        State.CanCalibrate = zeroKey != null && State.TrackingOn;
        UpdateStatus();
        State.Notify();
    }

    private StrayWindows.Box? fence;

    /// <summary>The pointer held off the glasses' own display while the Space covers it (PointerFence). The displays are
    /// asked about once a second; while they are changing the pointer is free.</summary>
    private void FencePointer()
    {
        if (picture == null || standIn != null || glassesMirrored || floating.Count == 0 || !DisplaysQuiet) fence = null;
        else if (fence == null || ticks % 4 == 1)
        {
            List<DisplayInfo> all = Displays.List();
            DisplayInfo? g = glassesDisplay is DisplayInfo was ? all.Find(d => d.GdiName == was.GdiName) : null;
            fence = g == null ? null : PointerFence.Around(all.Where(d => d.GdiName != g.GdiName).Select(WindowSweeper.Bounds), WindowSweeper.Bounds(g));
        }
        Pointer.Fence(fence);
    }

    private void TrackPointer()
    {
        if (floating.Count == 0 || Pointer.Position is not (int x, int y))
        {
            if (pointerScreen != null) SetPointerScreen(null);
            return;
        }
        int on = floating.FindIndex(d => d.Contains(x, y));
        int? now = on >= 0 ? on : null;
        if (now != pointerScreen) SetPointerScreen(now);
        if (now != null) State.PointerVisitedScreen = true;
        // The pointer has no business on the glasses' own display, where it cannot be found: it is put back at the
        // nearest point of this PC's screen, so it stops at the edge rather than jumping. With no screen of the PC's own
        // on (a laptop's turned off, Pierre Zammit, 30 Dec 2026) that is the nearest floating screen.
        if (glassesDisplay is DisplayInfo g && standIn == null && g.Contains(x, y))
        {
            var screens = Displays.Own(Displays.List()) is DisplayInfo own ? new List<DisplayInfo> { own } : floating;
            if (StrayWindows.Nearest(x, y, screens.Select(WindowSweeper.Bounds)) is (int px, int py)) Pointer.MoveTo(px, py);
        }
        if (!Store.S.PointerFollowsHead || State.Steady || headPose is not HeadPose pose || now is not int here)
        {
            lookedAt = null;
            return;
        }
        // The head has to rest on another screen for a moment before the pointer goes there.
        if (LookTarget.Hit(HeadQuat(pose), placements) is not (int index, _, _) || index == here || index >= floating.Count)
        {
            lookedAt = null;
            return;
        }
        if (lookedAt is (int was, double since) && was == index)
        {
            if (Now - since >= 0.45)
            {
                Pointer.MoveTo(floating[index], 0.5, 0.5);
                lookedAt = null;
            }
        }
        else
        {
            lookedAt = (index, Now);
        }
    }

    private readonly WindowSweeper sweeper = new();

    /// <summary>
    /// Windows on the glasses' own display go to the main display, or to the floating screen that is meant to be it while
    /// Windows still has the glasses as main (StrayWindows). Only while the Space covers that display and the displays
    /// have settled.
    /// </summary>
    private void SweepWindows()
    {
        if (picture == null || standIn != null || glassesMirrored || floating.Count == 0 || !DisplaysQuiet) return;
        List<DisplayInfo> all = Displays.List();
        // As Windows has it now: the one kept from the last change may have been moved since.
        if (glassesDisplay is not DisplayInfo was || all.Find(d => d.GdiName == was.GdiName) is not DisplayInfo g) return;
        DisplayInfo? to = Displays.MainOf(all);
        if (to == null || to.GdiName == g.GdiName || StrayWindows.IsOn(WindowSweeper.Bounds(to), WindowSweeper.Bounds(g)))
        {
            string name = floating[Math.Max(MainDisplay.FloatingIndex(Store.S.MainScreen, floating.Count), 0)].GdiName;
            to = all.Find(d => d.GdiName == name && d.GdiName != g.GdiName);
        }
        if (to != null) sweeper.Sweep(g, to);
    }

    private void SetPointerScreen(int? on)
    {
        pointerScreen = on;
        State.PointerScreen = on;
        lock (frameGate) renderOptions = renderOptions with { Focused = on };
    }

    private static Quat HeadQuat(HeadPose pose)
    {
        (double yaw, double pitch) = pose.YawPitchDeg;
        return Quat.AboutY(yaw * Math.PI / 180) * Quat.AboutX(pitch * Math.PI / 180);
    }

    /// <summary>
    /// The next saved arrangement (Ctrl+Alt+Home), in the order they were saved, after the one in use now; its name
    /// shows in the glasses. In Steady mode it puts Steady mode's row as saved (size, gap, bigger screen).
    /// </summary>
    private void NextArrangement()
    {
        List<SpacePreset> saved = Store.S.Presets;
        if (saved.Count == 0)
        {
            ShowNote("No saved arrangements yet", "Save one from the control panel's Arrangement button or in Settings, Space.", 5);
            return;
        }
        bool steady = State.Steady;
        int now = saved.FindIndex(p => Store.S.Matches(p, steady));
        int next = (now + 1) % saved.Count;
        SpacePreset preset = saved[next].Copy();
        Store.Update(s => s.Apply(preset));
        Log.P($"shortcut: saved arrangement {next + 1} of {saved.Count}");
        ShowNote(preset.Name, $"Saved arrangement {next + 1} of {saved.Count}", 2.5);
    }

    /// <summary>A note at the top of the screen in front: the one the pointer is on, else Windows' main floating
    /// screen, else the first; the PC's screen when the glasses show that. Nothing when there is no Space.</summary>
    private void ShowNote(string title, string line, double seconds)
    {
        DisplayInfo? screen = null;
        if (floating.Count > 0)
        {
            int main = MainDisplay.FloatingIndex(Store.S.MainScreen, floating.Count);
            int i = pointerScreen is int p && p < floating.Count ? p : main >= 0 && main < floating.Count ? main : 0;
            screen = floating[i];
        }
        else if (mirrored is DisplayInfo m) screen = m;
        if (screen is not DisplayInfo on) return;
        note ??= new GlassesNote();
        note.Show(on, title, line, seconds);
    }

    /// <summary>The pointer goes to the screen the head points at, where it points.</summary>
    private void PointerToLookedScreen()
    {
        if (headPose is not HeadPose pose || State.Steady) return;
        if (LookTarget.Hit(HeadQuat(pose), placements) is (int index, double u, double v) && index < floating.Count)
            Pointer.MoveTo(floating[index], u, v);
    }

    /// <summary>Every display as Windows has it now, for the control panel's map.</summary>
    private void PublishDisplayTiles()
    {
        var tiles = new List<DisplayTile>();
        if (floating.Count > 0)
        {
            if (Displays.Own(Displays.List()) is DisplayInfo own)
                tiles.Add(new DisplayTile(-1, "This PC", new Rect(own.X, own.Y, own.Width, own.Height)));
            for (int i = 0; i < floating.Count; i++)
                tiles.Add(new DisplayTile(i, $"Screen {i + 1}", new Rect(floating[i].X, floating[i].Y, floating[i].Width, floating[i].Height)));
        }
        if (!tiles.SequenceEqual(State.DisplayTiles)) State.DisplayTiles = tiles;
    }

    /// <summary>The glowing tab on the edge of the PC's screen that the floating screens lie beyond, until the pointer
    /// has been across once this session.</summary>
    private void UpdateEdgeHint()
    {
        DisplayInfo? own = floating.Count > 0 && !State.PointerVisitedScreen && !State.PocketMode ? Displays.Own(Displays.List()) : null;
        string? edge = own == null ? null : ControlPanel.MapLayout.EdgeWord(State.DisplayTiles);
        if (own == null || (edge != "right" && edge != "left"))
        {
            edgeHint?.Close();
            edgeHint = null;
            return;
        }
        edgeHint ??= new EdgeHint();
        edgeHint.Show(own, edge == "right");
    }

    private void UpdateStatus()
    {
        if (quitting) return;
        string line;
        if (State.GlassesName is string name)
        {
            var parts = new List<string> { name };
            if (picture == null)
            {
                if (glassesMirrored)
                {
                    // Windows is duplicating: Pocket XR stays off the glasses until they are a screen of their own.
                    parts.Add("the glasses show a copy of this screen: Pocket XR is asking Windows to extend onto them (Win+P, Extend)");
                }
                else
                {
                    // The glasses are on USB but Windows has no display for them: no picture is reaching them.
                    parts.Add(State.TrackingOn ? "head tracking on, no picture reaching the glasses yet" : "no picture reaching the glasses yet");
                }
            }
            else
            {
                if (mirrored != null) parts.Add("showing this PC's screen");
                if (State.Steady) parts.Add("Steady mode");
                else if (State.TrackingOn) parts.Add("head tracking on");
                else if (headPose != null && poseReader == null) parts.Add("head tracking starting");
                // Glasses whose head tracking is the USB HID switch, with it off: say where it is (it is off by
                // default, and a tester's XBX report read only "0 reports a second via nothing", 22 Nov 2026).
                else if (glasses is Glasses gh && gh.HidImu && !gh.NetworkImu && !Store.S.HidTracking)
                    parts.Add("head tracking off: turn it on in Settings, Experimental");
                if (State.Stereo && !State.Steady) parts.Add("3D");
                parts.Add($"{(int)Math.Round(State.Fps)} fps");
            }
            if (State.Busy) parts.Add("changing settings…");
            line = string.Join(" · ", parts);
        }
        else
        {
            line = "Plug in your glasses.";
        }
        if (line != State.StatusLine)
        {
            State.StatusLine = line;
            messages?.SetTip(line.Length > 0 ? "Pocket XR · " + line : "Pocket XR");
        }
    }

    // MARK: actions

    public void Recentre()
    {
        bool kept = false;
        if (State.Steady)
        {
            settings?.RecentreCanvas();
            ResetSteadyScroll();
        }
        else
        {
            // Recentre is "in front of me, now", up and down too: a move by hand is undone first. With "Recentre follows
            // head tilt" off it is sideways only, and a height chosen by hand stays while the head is near it
            // (RecentreHeight).
            double headPitch = headPose?.HeadYawPitchDeg.Pitch ?? 0;
            kept = State.TrackingOn && Store.S.HeadTracking && !Store.S.RecentreFollowsTilt
                && RecentreHeight.Kept(Store.S, headPitch, SpaceLayout.Middle(placements).PitchDeg);
            if (Store.S.OffsetYawDeg != 0 || (!kept && Store.S.OffsetPitchDeg != 0))
            {
                Store.Update(s =>
                {
                    s.OffsetYawDeg = 0;
                    if (!kept) s.OffsetPitchDeg = 0;
                });
                Recompute();
            }
            (double yawDeg, _) = SpaceLayout.Middle(placements);
            headPose?.Recentre(yawDeg, Store.S.RecentreFollowsTilt, keepTilt: kept,
                middlePitchDeg: RecentreHeight.MiddleMovedDeg(placements, Store.S));
        }
        State.Recentred = true;
        Log.P(kept ? FormattableString.Invariant($"recentre, sideways only: the height set by hand is kept ({Store.S.OffsetPitchDeg:0.0} deg)")
            : FormattableString.Invariant($"recentre, the head {headPose?.HeadYawPitchDeg.Pitch ?? 0:0.0} deg up, {(Store.S.RecentreFollowsTilt ? "taken" : "not taken")}"));
        State.Notify();
    }

    public void Adjust(SpaceAdjust a)
    {
        if (State.Steady)
        {
            // The glasses hold one flat picture: size is the only thing to change, and nearer or further are the
            // same thing to the eye. Layout and curve do not apply.
            double by = a switch { SpaceAdjust.Bigger or SpaceAdjust.Nearer => 0.1, SpaceAdjust.Smaller or SpaceAdjust.Further => -0.1, _ => 0 };
            if (by != 0) Store.Update(s => s.SteadyZoom += by);
            return;
        }
        Store.Update(s =>
        {
            switch (a)
            {
                case SpaceAdjust.Bigger: s.WidthDeg += 5; break;
                case SpaceAdjust.Smaller: s.WidthDeg -= 5; break;
                case SpaceAdjust.Nearer: s.Distance -= 0.2; break;
                case SpaceAdjust.Further: s.Distance += 0.2; break;
                case SpaceAdjust.MoreCurve: s.Curve += 0.25; break;
                case SpaceAdjust.LessCurve: s.Curve -= 0.25; break;
                case SpaceAdjust.NextLayout:
                    ArrangeLayout[] choices = SpaceLayout.Choices(Math.Max(State.VirtualScreens, 1));
                    int i = Array.IndexOf(choices, s.Layout);
                    if (choices.Length > 0) s.Layout = choices[(i + 1) % choices.Length];
                    break;
            }
        });
    }

    public void SetSteady(bool on)
    {
        if (settings == null || !State.SteadyAvailable) return;
        Log.P($"Steady mode: asked {(on ? "on" : "off")}");
        // Remembered for the next time the glasses connect or Pocket XR starts.
        if (Store.S.SteadyOn != on) Store.Update(s => s.SteadyOn = on);
        // The user has chosen: nothing is waiting to come back on, and 3D may be asked for again.
        resumingSteady = false;
        modeAskedAt = Now;
        settings.SetSteady(on);
    }

    public void NudgeSpace(double yawDeg, double pitchDeg) => MoveSpace(yawDeg, pitchDeg, save: true);

    /// <summary>
    /// The whole Space moved by hand, kept within reach (SpaceReach). In Steady mode the glasses hold the picture, so
    /// the row slides along it instead. [save] false leaves the settings file to be written when the move ends
    /// (Ctrl+Alt and the pointer move it 60 times a second).
    /// </summary>
    private void MoveSpace(double yawDeg, double pitchDeg, bool save)
    {
        if (State.Steady)
        {
            steadyRow.Slide(yawDeg * SteadyScroll.Scale);
            return;
        }
        PanelPlacement[] now = placements;
        Store.Update(s => (s.OffsetYawDeg, s.OffsetPitchDeg) = SpaceReach.Move(now, s.OffsetYawDeg, s.OffsetPitchDeg, yawDeg, pitchDeg), save);
    }

    /// <summary>The screen next to the middle one, on the left ([step] -1) or the right (+1), to the middle of the view.</summary>
    private void ScreenToMiddle(int step)
    {
        PanelPlacement[] now = placements;
        if (now.Length < 2) return;
        if (State.Steady)
        {
            steadyRow.SlideToNext(now.Select(p => p.YawDeg).ToArray(), step);
            return;
        }
        // The screen nearest the middle of the view, then its neighbour that way (left is positive yaw).
        double[] yaws = now.Select(p => p.YawDeg).ToArray();
        double? to = SteadyScroll.NextStop(yaws, 0, step);
        if (to is double slide) MoveSpace(slide, 0, save: true);
    }

    public void NudgeScreen(int index, double yawDeg, double pitchDeg)
    {
        if (State.Steady) return;
        Store.Update(s => s.MoveScreen(index, yawDeg, pitchDeg));
    }

    public void ResetScreenMoves() => Store.Update(s =>
    {
        s.ScreenYawDeg = new List<double>();
        s.ScreenPitchDeg = new List<double>();
    });

    public void LineUp() => Store.Update(s =>
    {
        s.ScreenYawDeg = new List<double>();
        s.ScreenPitchDeg = new List<double>();
        s.OffsetPitchDeg = 0;
    });

    public void MovePointer(int? toScreen)
    {
        if (toScreen is int index)
        {
            if (index >= 0 && index < floating.Count) Pointer.MoveTo(floating[index], 0.5, 0.5);
        }
        else if (Displays.Own(Displays.List()) is DisplayInfo own)
        {
            Pointer.MoveTo(own, 0.5, 0.5);
        }
    }

    public void OpenControlPanel() => ShowWindow(ref controlPanel, () => ControlPanel.Window(Store, State, this), "control panel");
    public void OpenSettings() => ShowWindow(ref settingsWindow, () => SettingsWindow.Window(Store, State, this), "settings");
    public void OpenTour() => ShowWindow(ref tourWindow, () => TourWindow.Window(Store, State, this), "tour");

    /// <summary>Makes the window on first use, in the middle of the PC's own screen, and brings it to the front.</summary>
    private void ShowWindow(ref PxWindow? window, Func<PxWindow> make, string what)
    {
        if (quitting) return;
        try
        {
            if (window == null)
            {
                window = make();
                Rect area = SystemParameters.WorkArea;
                window.Loaded += (s, _) =>
                {
                    var w = (Window)s;
                    w.Left = area.Left + (area.Width - w.ActualWidth) / 2;
                    w.Top = area.Top + Math.Max((area.Height - w.ActualHeight) / 2, 0);
                };
                // Every window stays on the screen it is on (the control panel also caps its own height).
                if (what != "control panel") ScreenFit.Keep(window, height: false);
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Show();
            // Windows may refuse to bring a window forward (Pocket XR started by itself, at sign-in, or from another
            // program, while the person works in another window): put on top for a moment, it comes up above the
            // others without taking the keyboard from what they are doing. Seen on the Steam Deck, 17 Nov 2026.
            if (!window.Activate())
            {
                window.Topmost = true;
                window.Topmost = false;
            }
        }
        catch (Exception e)
        {
            Log.P($"{what}: could not open: {e}");
        }
    }

    /// <summary>Brings Pocket XR's windows back to the PC's own screen when Windows has moved one onto the glasses'
    /// display or a floating screen, where it cannot be seen.</summary>
    private void KeepWindowsOnOwnScreen()
    {
        if (Displays.Own(Displays.List()) is not DisplayInfo own) return;
        foreach (PxWindow? w in new[] { controlPanel, settingsWindow, tourWindow })
        {
            if (w == null || !w.IsVisible || w.WindowState == WindowState.Minimized) continue;
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out NativeRect r)) continue;
            int midX = (r.Left + r.Right) / 2, midY = (r.Top + r.Bottom) / 2;
            if (own.Contains(midX, midY)) continue;
            Log.P($"{w.Title}: was off the PC's own screen, moved back");
            SetWindowPos(hwnd, IntPtr.Zero, own.X + (own.Width - (r.Right - r.Left)) / 2, own.Y + Math.Max((own.Height - (r.Bottom - r.Top)) / 2, 0), 0, 0, 0x0001 | 0x0004);
        }
    }

    public void ToggleLauncher()
    {
        if (floating.Count == 0) return;
        launcher ??= new LauncherController(Store, State, this);
        launcher.Toggle(floating[Math.Min(pointerScreen ?? 0, floating.Count - 1)]);
        State.LauncherOpen = launcher.IsOpen;
        State.Notify();
    }

    public void SetPocketMode(bool on)
    {
        if (on == State.PocketMode) return;
        // With no floating screen there is nowhere for the pointer to be.
        if (on && floating.Count == 0) return;
        Log.P($"Pocket mode: {(on ? "on" : "off")}");
        pocket ??= new PocketMode(State, this);
        // The control panel is where it was when the PC's screen comes back.
        if (on) panelShownBeforePocket = controlPanel?.IsVisible ?? false;
        pocket.Set(on);
        if (!on && panelShownBeforePocket) OpenControlPanel();
    }

    public void SetHands(bool on)
    {
        Log.P($"hand tracking: asked {(on ? "on" : "off")}");
        if (on) hands?.Start();
        else hands?.Stop();
        State.Notify();
    }

    public void ChooseHandsCamera(int index) => hands?.ChooseCamera(index);
    public void BeginHandCalibration() => hands?.BeginCalibration();
    public void ResetHandCalibration() => hands?.ResetCalibration();
    public void BeginHandReach() => hands?.BeginReach();
    public void ResetHandReach() => hands?.ResetReach();

    // MARK: what hand tracking asks of the app (IHandsHost)

    public bool AimPointer(double headYawDeg, double headPitchDeg)
    {
        // In Steady mode the glasses place the picture themselves, and the app does not know where it sits.
        if (State.Steady || headPose is not HeadPose pose) return false;
        Quat ray = HeadQuat(pose) * (Quat.AboutY(headYawDeg * Math.PI / 180) * Quat.AboutX(headPitchDeg * Math.PI / 180));
        PanelPlacement[] panels;
        lock (frameGate) panels = placements;
        List<DisplayInfo> shown = Shown;
        if (LookTarget.Hit(ray, panels) is not (int index, double u, double v) || index >= shown.Count) return false;
        Pointer.MoveTo(shown[index], u, v);
        return true;
    }

    /// <summary>The screens drawn in the glasses, in the panels' order: the floating screens, or the PC's own screen
    /// when there are none (no virtual display driver, or a stand-in test).</summary>
    private List<DisplayInfo> Shown => floating.Count > 0 ? floating : mirrored is DisplayInfo own ? new List<DisplayInfo> { own } : new();

    public bool PlacePointer(double u, double v)
    {
        List<DisplayInfo> shown = Shown;
        if (shown.Count == 0) return false;
        int index = Math.Min(pointerScreen ?? 0, shown.Count - 1);
        if (!State.Steady && headPose is HeadPose pose)
        {
            PanelPlacement[] panels;
            lock (frameGate) panels = placements;
            if (LookTarget.Hit(HeadQuat(pose), panels) is (int looked, _, _) && looked < shown.Count) index = looked;
        }
        Pointer.MoveTo(shown[index], Math.Clamp(u, 0.002, 0.998), Math.Clamp(v, 0.002, 0.998));
        return true;
    }

    public (double U, double V)? PointerShares
    {
        get
        {
            if (Pointer.Position is not (int x, int y) || Shown.Find(d => d.Contains(x, y)) is not DisplayInfo on) return null;
            return ((double)(x - on.X) / Math.Max(on.Width - 1, 1), (double)(y - on.Y) / Math.Max(on.Height - 1, 1));
        }
    }

    public void PointerButton(bool down) => Pointer.Button(down);
    public void PointerWheel(int up, int right) => Pointer.Wheel(up, right);

    public DisplayInfo? FloatingScreen(int index) => index >= 0 && index < Shown.Count ? Shown[index] : null;

    public (double Yaw, double Pitch) HeadDeg => headPose is HeadPose pose ? pose.YawPitchDeg : (0, 0);
    public void OpenCameraSettings() => Open("ms-settings:privacy-webcam");

    public void SendLogs() => Platform.SendLogs.Run(State.Version);

    public void SaveGlassesReport()
    {
        List<UsbDeviceInfo> usb = UsbDevices.List();
        List<DisplayInfo> listed = Displays.List();
        List<string> shown = listed.Select(d => $"{(d.Name.Length > 0 ? d.Name : d.GdiName)}: {d.Width} x {d.Height}, {Math.Round(d.RefreshHz)} Hz ({Displays.Why(d, listed)})").ToList();
        string tracking = $"{State.ImuHz} reports a second via {imu?.ConnectedVia ?? hidImu?.ConnectedVia ?? poseReader?.ConnectedVia ?? "nothing"}, bias {(State.BiasReady ? "learnt" : "learning")}";
        if (poseReader != null) tracking += $"; glasses bridge: {poseReader.Note}";
        // USB HID glasses: whether the switch is on, and what the reader is doing (an XBX report could not tell).
        if (glasses is Glasses gh && gh.HidImu && !gh.NetworkImu)
            tracking += Store.S.HidTracking
                ? $"; USB HID head tracking on: {hidImu?.Note ?? "not started"}"
                : "; USB HID head tracking is off (Settings, Experimental, \"Head tracking for XREAL Air, XBX A01 and VITURE (USB HID)\")";
        string text = GlassesReport.Text(State.Version, RuntimeInformation.OSDescription, glasses, usb,
            GlassesNet.Routes().Select(r => r.Description).ToList(), shown, settings == null ? null : settingsState, tracking);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
        string file = Path.Combine(Platform.SendLogs.Downloads(), $"Pocket XR glasses report {stamp}.txt");
        try
        {
            File.WriteAllText(file, text);
            Log.P("glasses report: saved");
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        }
        catch (Exception e)
        {
            Log.P($"glasses report: not saved: {e.Message}");
        }
    }

    public void ExportSettings()
    {
        var dialog = new SaveFileDialog { FileName = "Pocket XR settings.json", Filter = "Pocket XR settings (*.json)|*.json", Title = "Save settings to a file" };
        if (dialog.ShowDialog() != true) return;
        try { File.WriteAllBytes(dialog.FileName, Store.Exported()); }
        catch (Exception e) { Log.P($"settings: not saved to a file: {e.Message}"); }
    }

    public void ImportSettings()
    {
        var dialog = new OpenFileDialog { Filter = "Pocket XR settings (*.json)|*.json|All files (*.*)|*.*", Title = "Restore settings from a file" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (!Store.Restore(File.ReadAllBytes(dialog.FileName)))
                MessageBox.Show("That is not a Pocket XR settings file.", "Pocket XR", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception e)
        {
            Log.P($"settings: not restored from a file: {e.Message}");
        }
    }

    public void OpenDisplaySettings() => Open("ms-settings:display");
    public void OpenDriverHelp() => ShowWindow(ref driverWindow, () => DriverHelp.Window(State, this), "driver help");

    public void DownloadDriver()
    {
        Log.P("driver: download of Parsec's virtual display driver asked for");
        Open(DriverHelp.DownloadUrl);
    }

    private PxWindow? driverWindow;

    /// <summary>0.4.15: the driver was offered once already because the glasses are the only screen.</summary>
    private bool glassesOnlyOffered;

    /// <summary>0.4.16: Windows' desktop is shown on the glasses as it is (glasses only, no floating screens): 2D.
    /// Read on the settings thread.</summary>
    private volatile bool desktopOnGlasses;

    /// <summary>Every few seconds while there is no driver: is one there now? Then the floating screens are made at
    /// once, with nothing to restart.</summary>
    private void LookForDriver()
    {
        if (State.DriverReady || ticks % 12 != 0) return;
        VirtualDisplays.DriverInfo? driver = VirtualDisplays.Probe(out string why);
        if (driver == null)
        {
            State.DriverWhy = why;
            return;
        }
        Log.P($"virtual display driver: found now: {driver.Name}, version {driver.Version}, makes at most {driver.MaxScreens?.ToString() ?? "an unknown number of"} displays");
        DriverFound(driver);
        State.DriverReady = true;
        State.DriverWhy = "";
        State.Notify();
        if (glassesDisplay != null && standIn == null)
        {
            // The glasses are showing this PC's screen: their picture is made again, with floating screens.
            picture?.Dispose();
            picture = null;
            glassesDisplay = null;
            ScreensChanged();
        }
    }

    private static void Open(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); }
        catch (Exception e) { Log.P($"open {what}: {e.Message}"); }
    }

    public void RestartApp()
    {
        Log.P("restart asked");
        bool steady = State.Steady;
        Leave(() =>
        {
            if (Environment.ProcessPath is string exe)
                Process.Start(new ProcessStartInfo(exe, steady ? "--resume-steady" : "") { UseShellExecute = false });
            app.Shutdown();
        });
    }

    public void OpenPcScreen()
    {
        // Only for glasses plugged into this PC: without them it opened a window on the monitor (Mike's glasses were on
        // his phone, 20 Nov 2026).
        if (State.GlassesName == null && standIn == null)
        {
            Log.P("pc screens: no glasses on this PC: said so instead of opening one");
            PhonePrompts.Tell(ui, PcScreens.PcScreenLauncher.Title, PcScreens.PcScreenLauncher.NoGlasses);
            return;
        }
        if (!PcScreens.PcScreenLauncher.Available)
        {
            Log.P("pc screens: Moonlight's core (moonlight-pxr.dll) is not beside the app");
            return;
        }
        PcScreens.PcScreenLauncher.OpenNext(floating);
    }

    /// <summary>
    /// "Use the glasses' buttons", as on the Steam Deck (0.7.6): head tracking stops and every file on the glasses
    /// closes (no motion stream, no heartbeat), so their own buttons work, for brightness say; off takes them back. Not
    /// kept across a restart. On the XBX the buttons come back only once the glasses reset themselves after the
    /// heartbeat stops (1 to 3 minutes on a Deck); no public driver documents a command that ends that mode sooner.
    /// </summary>
    public void SetGlassesButtons(bool on)
    {
        if (State.GlassesButtons == on) return;
        State.GlassesButtons = on;
        Log.P($"use the glasses' buttons: {(on ? "on: head tracking paused, the glasses let go" : "off: head tracking back")}");
        StopTracking();
        if (glasses is Glasses g) StartTracking(g);
        State.Notify();
    }

    public void SetPhoneStreams(bool on)
    {
        Log.P($"let my phone stream this PC: {(on ? "on" : "off")}");
        Store.Update(s => s.PhoneStreamsPc = on);
    }

    public void ForgetPhones()
    {
        PcHost.PhoneTokens.Forget();
        var clients = phoneHost?.Clients ?? new PcHost.HostClients();
        foreach (var c in clients.All()) clients.Remove(c.UniqueId);
        Log.P("phones forgotten: each asks again, and pairs again with this PC");
    }

    public void SetUpApollo() => PcHost.ApolloSetup.Run();

    /// <summary>
    /// This PC's own host (no Apollo needed), the phone link on port 47610 (what the PC helper did: finding this PC,
    /// pairing with no typing, PC VR, Apollo's PINs) and the sound keeper, started off the app's thread. A PC helper
    /// still running as its own program is stopped first: it holds the same port.
    /// </summary>
    private void StartPhone()
    {
        if (phoneStarting || phoneLink != null || quitting) return;
        phoneStarting = true;
        State.PhoneStatus = "Starting…";
        State.Notify();
        new Thread(() =>
        {
            string? moved = PcHost.OldHelper.MoveOver();
            if (moved != null) Log.P($"old PC helper: {moved}; Pocket XR does its jobs now");
            PcHost.HostServer? h = null;
            try
            {
                h = new PcHost.HostServer(PcHost.HostServer.DefaultBasePort, null);
                h.Look = () => (Store.S.Readability, Store.S.TextScale);
                var host = h;
                host.PinAsked += () => ui.BeginInvoke(() => PinSoon(host));
                host.Start();
            }
            catch (Exception e)
            {
                Log.P($"host: could not start: {e.Message}");
                try { h?.Dispose(); } catch (Exception) { }
                h = null;
            }
            var link = new PcHost.PhoneLink((title, text) => PhonePrompts.Ask(ui, title, text), h);
            link.Start();
            var sound = new PcHost.SoundKeeper();
            ui.BeginInvoke(() =>
            {
                phoneStarting = false;
                if (quitting || !Store.S.PhoneStreamsPc)
                {
                    Stopping(h, link, sound);
                    return;
                }
                phoneHost = h;
                phoneLink = link;
                soundKeeper = sound;
                State.PhoneStatus = h != null
                    ? $"On. Your phone finds this PC as {h.Name}."
                    : "On, but this PC's own host could not start (the log says why). PC VR and Apollo still work.";
                State.Notify();
            });
        }) { IsBackground = true, Name = "Phone start" }.Start();
    }

    private void StopPhone()
    {
        var (h, link, sound) = (phoneHost, phoneLink, soundKeeper);
        phoneHost = null;
        phoneLink = null;
        soundKeeper = null;
        pinWindow?.Close();
        State.PhoneStatus = null;
        State.Notify();
        new Thread(() => Stopping(h, link, sound)) { IsBackground = true, Name = "Phone stop" }.Start();
    }

    private static void Stopping(PcHost.HostServer? h, PcHost.PhoneLink? link, PcHost.SoundKeeper? sound)
    {
        try { link?.Dispose(); } catch (Exception e) { Log.P($"phone link: stop: {e.Message}"); }
        try { sound?.Dispose(); } catch (Exception) { }
        try { h?.Dispose(); } catch (Exception e) { Log.P($"host: stop: {e.Message}"); }
    }

    /// <summary>A phone waits at the PIN step: the PIN box, unless the phone link brings the PIN within 3 s.</summary>
    private void PinSoon(PcHost.HostServer host)
    {
        var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        later.Tick += (_, _) =>
        {
            later.Stop();
            if (!host.PinWanted || pinWindow != null || quitting) return;
            Log.P("host: a phone waits for its PIN: showing the PIN box");
            pinWindow = PhonePrompts.PinWindow(pin => host.SubmitPin(pin, null), () => host.PinWanted);
            pinWindow.Closed += (_, _) => pinWindow = null;
            pinWindow.Show();
            pinWindow.Activate();
        };
        later.Start();
    }

    public void Quit()
    {
        Log.P("quit");
        PcScreens.PcScreenLauncher.CloseAll();
        Leave(() => app.Shutdown());
    }

    /// <summary>Stops drawing, puts the glasses back as they were, then calls [then] on the main thread (within 20 s
    /// at most).</summary>
    private void Leave(Action then)
    {
        if (quitting) return;
        quitting = true;
        Pointer.Fence(null);
        Store.SaveNow();
        // The PC's own screen back before anything else goes.
        RestorePcScreen("Pocket XR is stopping");
        // Nothing of Pocket XR's is left over the PC's screen.
        pocket?.Set(false);
        edgeHint?.Close();
        note?.Close();
        grab?.Stop();
        controllerInput?.Stop();
        launcher?.Close();
        trayMenu?.Close();
        State.StatusLine = "Putting the glasses back…";
        messages?.SetTip("Pocket XR · " + State.StatusLine);
        State.Notify();
        picture?.Dispose();
        picture = null;
        StopTracking();
        hands?.Stop();
        bool done = false;
        void Finish()
        {
            if (done) return;
            done = true;
            RemoveDisplays();
            then();
        }
        if (settings == null)
        {
            Finish();
            return;
        }
        settings.Restore(() => ui.BeginInvoke(Finish));
        // Never hang on glasses that stopped answering. Leaving Steady mode takes more steps, so it gets longer.
        var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(State.Steady ? 30 : 20) };
        limit.Tick += (_, _) =>
        {
            limit.Stop();
            Finish();
        };
        limit.Start();
    }

    public void Dispose()
    {
        quitting = true;
        Pointer.Fence(null);
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        timer?.Stop();
        picture?.Dispose();
        if (pcScreenOff.Held) RestorePcScreen("Pocket XR is closing");
        displays?.Dispose();
        imu?.Stop();
        hidImu?.Stop();
        poseReader?.Stop();
        settings?.Stop();
        messages?.Dispose();
        showSignal?.Dispose();
        quitSignal?.Dispose();
        // This copy's record goes with it (only if it is still this copy's).
        try
        {
            if (RunningCopy.Read(File.ReadAllText(Program.RunningFile)) is var (_, _, pid) && pid == Environment.ProcessId)
                File.Delete(Program.RunningFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Stopping(phoneHost, phoneLink, soundKeeper);
    }

    // MARK: shortcuts

    private void RegisterShortcuts()
    {
        if (messages == null) return;
        messages.RemoveHotKeys();
        var taken = new HashSet<string>();
        if (Store.S.Shortcuts && !shortcutsPaused)
        {
            for (int i = 0; i < Shortcut.All.Length; i++)
            {
                Shortcut sc = Shortcut.All[i];
                if (!messages.AddHotKey(i + 1, sc.Modifiers, sc.VirtualKey, sc.Repeats, () => RunShortcut(sc.Id)))
                {
                    Log.P($"shortcut {sc.Keys} ({sc.Title}): another app already uses these keys");
                    taken.Add(sc.Id);
                }
            }
        }
        if (!shortcutsPaused)
        {
            State.ShortcutsTaken = taken;
            State.Notify();
        }
    }

    private bool shortcutsPaused;

    public void PauseShortcuts(bool paused)
    {
        if (paused == shortcutsPaused) return;
        shortcutsPaused = paused;
        RegisterShortcuts();
    }

    public string? ChangeShortcut(string id, ShortcutKeys keys)
    {
        Shortcut sc = Shortcut.Find(id);
        if (!keys.Usable) return "Use Ctrl, Alt or the Windows key with it.";
        Shortcut? clash = Array.Find(Shortcut.All, o => o.Id != id && o.Current == keys);
        if (clash != null) return $"{keys.Text} is already {clash.Title}.";
        if (messages != null)
        {
            // Pocket XR's own keys are let go while new ones are pressed, so a refusal here is another app's.
            messages.RemoveHotKeys();
            bool free = messages.KeysFree(keys.Modifiers, keys.VirtualKey);
            RegisterShortcuts();
            if (!free) return $"Another app already uses {keys.Text}. Choose other keys.";
        }
        ShortcutChoices.Set(id, keys);
        Log.P($"shortcut {sc.Title}: now {keys.Text}");
        RegisterShortcuts();
        Store.Update(_ => { }); // nothing changes; the windows show the new keys on the next sync
        State.Notify();
        return null;
    }

    public void ResetShortcut(string? id)
    {
        if (id == null) ShortcutChoices.ResetAll(); else ShortcutChoices.Reset(id);
        Log.P($"shortcut {(id == null ? "every one" : Shortcut.Find(id).Title)}: back to the usual keys");
        RegisterShortcuts();
        State.Notify();
    }

    private void RunShortcut(string id)
    {
        switch (id)
        {
            case "recentre": Recentre(); break;
            case "steady": SetSteady(!State.Steady); break;
            case "launcher": ToggleLauncher(); break;
            case "pocket": SetPocketMode(!State.PocketMode); break;
            case "hands": SetHands(!State.HandsRunning); break;
            case "bigger": Adjust(SpaceAdjust.Bigger); break;
            case "smaller": Adjust(SpaceAdjust.Smaller); break;
            case "nearer": Adjust(SpaceAdjust.Nearer); break;
            case "further": Adjust(SpaceAdjust.Further); break;
            case "moreCurve": Adjust(SpaceAdjust.MoreCurve); break;
            case "lessCurve": Adjust(SpaceAdjust.LessCurve); break;
            case "layout": Adjust(SpaceAdjust.NextLayout); break;
            case "arrangement": NextArrangement(); break;
            case "rowLeft": ScreenToMiddle(-1); break;
            case "rowRight": ScreenToMiddle(1); break;
            case "depth": Store.Update(s => s.Want3D = !s.Want3D); break;
            case "pointer": PointerToLookedScreen(); break;
            case "quit": Log.P("shortcut: quit and put the screens back"); Quit(); break;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
}
