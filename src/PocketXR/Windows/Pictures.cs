using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using PocketXR.Core;
using PocketXR.Ui;

namespace PocketXR.Windows;

/// <summary>
/// Every window drawn to PNG files, with made-up but possible states, so the design can be looked at with no glasses
/// (PocketXR --render-ui FOLDER). The pictures show the look and the words; they prove nothing about the glasses.
/// </summary>
public static class Pictures
{
    /// <summary>A made-up state: [glasses] plugged in or not, [screens] floating screens laid out by the settings.</summary>
    public static AppState State(SettingsStore store, bool glasses, int screens, bool steady = false, int? pointerOn = null,
        bool driver = true, double yaw = 6, double pitch = -2)
    {
        var state = new AppState
        {
            GlassesName = glasses ? "XREAL Aura" : null,
            DisplayText = glasses ? "3840 x 1080, 60 Hz" : null,
            Stereo = glasses && !steady && store.S.Want3D,
            Fps = glasses ? 60 : 0,
            TrackingOn = glasses,
            ImuHz = glasses ? 1000 : 0,
            BiasReady = glasses,
            YawDeg = yaw, PitchDeg = pitch,
            LinkOpen = glasses,
            Steady = steady,
            SteadyAvailable = glasses,
            DriverReady = driver,
            DriverWhy = driver ? "" : "no virtual display driver Pocket XR knows is installed",
            VirtualScreens = glasses ? screens : 0,
            Capturing = glasses ? screens : 0,
            PointerScreen = pointerOn,
            StatusLine = glasses ? $"XREAL Aura · {screens} screens · head tracking on" : "Plug in your glasses.",
        };
        if (glasses && screens > 0)
        {
            state.Panels = Placements(store.S, screens, steady);
            // "This PC's screen in the glasses": the made-up PC's screen is the screen after the floating ones.
            state.OwnScreenInSpace = store.S.OwnScreenInGlasses;
            var tiles = new List<DisplayTile> { new(-1, "This PC", new Rect(0, 0, 1920, 1080)) };
            var sizes = Enumerable.Repeat((Width: 1920, Height: 1080), screens).ToList();
            var origins = DisplayGrid.Origins(state.Panels.Take(screens).ToList(), sizes);
            for (int i = 0; i < screens; i++)
                tiles.Add(new DisplayTile(i, $"Screen {i + 1}", new Rect(1920 + origins[i].X, origins[i].Y, 1920, 1080)));
            state.DisplayTiles = tiles;
        }
        return state;
    }

    /// <summary>Where the screens sit for these settings, as the controller works it out.</summary>
    public static List<PanelPlacement> Placements(SpaceSettings s, int screens, bool steady)
    {
        // With "This PC's screen in the glasses" on, the PC's own screen (16:9 here) is one more, kept last.
        double? own = s.OwnScreenInGlasses ? 16.0 / 9 : null;
        List<double> aspects = OwnScreenPanel.Aspects(Enumerable.Repeat(16.0 / 9, screens).ToList(), own, s.PcSide);
        if (steady)
        {
            const double fov = 12;
            double gap = s.SteadyGapDeg;
            double hfov = 2 * Math.Atan(Math.Tan(fov * Math.PI / 360) * (32.0 / 9)) * 180 / Math.PI;
            int n = aspects.Count;
            double each = Math.Max(2, (hfov * 0.96 - gap * (n - 1)) / n * s.SteadyZoom);
            return OwnScreenPanel.OwnLast(SpaceLayout.Row(aspects, each, SpaceLayout.DefaultDistance, gap), own != null, s.PcSide).ToList();
        }
        var panels = OwnScreenPanel.OwnLast(SpaceLayout.Arrange(s.Layout, aspects, s.WidthDeg, s.Distance, s.Curve), own != null, s.PcSide).ToList();
        for (int i = 0; i < panels.Count; i++)
        {
            PanelPlacement p = panels[i];
            p.YawDeg += s.OffsetYawDeg + (i < s.ScreenYawDeg.Count ? s.ScreenYawDeg[i] : 0);
            p.PitchDeg += s.OffsetPitchDeg + (i < s.ScreenPitchDeg.Count ? s.ScreenPitchDeg[i] : 0);
            panels[i] = p;
        }
        return panels;
    }

    /// <summary>
    /// The control panel for 1 to 6 screens in every layout they are offered, and 6 in two rows moved by hand, to see
    /// the Place pad keep every screen clear of its words and buttons: pad-N-LAYOUT.png. Only when asked for
    /// (PocketXR --render-ui FOLDER pad).
    /// </summary>
    public static void PadPictures(string folder)
    {
        void One(string name, SettingsStore store, AppState state)
        {
            var binder = new Binder();
            FrameworkElement column = ControlPanel.Column(store, state, new NoActions(), binder);
            UiRender.WindowPng(Path.Combine(folder, name), "Pocket XR", column, ControlPanel.Width, null, ControlPanel.StripRight(state, binder));
        }
        for (int n = 1; n <= ScreenCount.Max; n++)
        {
            foreach (ArrangeLayout layout in SpaceLayout.Choices(n))
            {
                var store = new SettingsStore(persist: false);
                int count = n;
                store.Update(s => { s.Screens = count; s.Layout = layout; });
                One($"pad-{n}-{layout.RawValue()}.png", store, State(store, glasses: true, screens: n, pointerOn: 0));
            }
        }
        var moved = new SettingsStore(persist: false);
        moved.Update(s => { s.Screens = 6; s.Layout = ArrangeLayout.Stacked; s.MoveScreen(0, 10, 12); });
        One("pad-6-stacked-moved.png", moved, State(moved, glasses: true, screens: 6, pointerOn: 0));
    }

    public static void ControlPanelPictures(string folder)
    {
        void One(string name, SettingsStore store, AppState state)
        {
            var binder = new Binder();
            FrameworkElement column = ControlPanel.Column(store, state, new NoActions(), binder);
            UiRender.WindowPng(Path.Combine(folder, name), "Pocket XR", column, ControlPanel.Width, null, ControlPanel.StripRight(state, binder));
        }

        var plain = new SettingsStore(persist: false);
        One("control-panel-1-no-glasses.png", plain, State(plain, glasses: false, screens: 0));
        One("control-panel-2-no-driver.png", plain, State(plain, glasses: false, screens: 0, driver: false));
        One("control-panel-3-two-screens.png", plain, State(plain, glasses: true, screens: 2, pointerOn: 0));

        // Unreleased (Chortlier): streaming to an Aura's puck, no glasses on this PC.
        var puck = new SettingsStore(persist: false);
        puck.Update(s => s.PhoneStreamsPc = true);
        AppState puckState = State(puck, glasses: false, screens: 0);
        puckState.PhoneStatus = "On. Your phone finds this PC as DESK Pocket XR.";
        One("control-panel-3b-phone-streams.png", puck, puckState);

        var three = new SettingsStore(persist: false);
        three.Update(s =>
        {
            s.Screens = 3;
            s.Layout = ArrangeLayout.MainSide;
            s.Curve = 0.5;
            s.SaveArrangement();
        });
        One("control-panel-4-three-screens.png", three, State(three, glasses: true, screens: 3, pointerOn: 1, yaw: -14, pitch: 3));

        // Six screens (0.4.11), in two rows.
        var six = new SettingsStore(persist: false);
        six.Update(s =>
        {
            s.Screens = 6;
            s.Layout = ArrangeLayout.Stacked;
        });
        One("control-panel-4b-six-screens.png", six, State(six, glasses: true, screens: 6, pointerOn: 4));

        // This PC's screen in the glasses: two floating screens and the PC's own, on their left.
        var own = new SettingsStore(persist: false);
        own.Update(s => s.OwnScreenInGlasses = true);
        One("control-panel-4c-own-screen.png", own, State(own, glasses: true, screens: 2, pointerOn: 0));

        var steady = new SettingsStore(persist: false);
        One("control-panel-5-steady.png", steady, State(steady, glasses: true, screens: 2, steady: true));

        var saved = new SettingsStore(persist: false);
        saved.Update(s => s.SaveArrangement());
        saved.Update(s =>
        {
            s.WidthDeg = 55;
            s.SaveArrangement();
        });
        UiRender.Png(Path.Combine(folder, "control-panel-6-arrangements.png"),
            ControlPanel.ArrangementList(saved, new NoActions(), () => { }));
    }
}
