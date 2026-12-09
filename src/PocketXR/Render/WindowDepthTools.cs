using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PocketXR.Core;
using PocketXR.Platform;
using Vortice.Direct3D11;

namespace PocketXR.Render;

/// <summary>
/// Depth between windows (WindowDepth) checked from a terminal, with no glasses: the made-up windows that
/// --render-space --window-depth draws, the report of where each level was drawn for each eye, and --window-depth,
/// which tries it on this PC's own desktop.
/// </summary>
public static class WindowDepthTools
{
    /// <summary>A bar of one colour on a window (or the desktop), found again in the drawn picture: where its middle is on the screen (0 to 1) and its level.</summary>
    internal readonly record struct Mark(string What, double U, double V, double Level, byte R, byte G, byte B);

    // MARK: - Made-up windows

    /// <summary>The made-up desktop of a 1920 x 1080 screen, front first: a taskbar kept on top, a window, and one behind it.</summary>
    private static readonly DeskWindow[] MadeUp =
    {
        new(1, 1, 0, 1032, 1920, 48, true),
        new(2, 2, 240, 150, 900, 540, false),
        new(3, 3, 780, 400, 900, 540, false),
    };

    /// <summary>A bar on each made-up window and on the desktop, 8 wide: which window (0 the desktop), its left, top and height, and its colour.</summary>
    private static readonly (string What, long Window, int X, int Y, int Height, byte R, byte G, byte B)[] Bars =
    {
        ("the taskbar", 1, 960, 1040, 32, 0xFF, 0x80, 0x00),
        ("the front window", 2, 500, 250, 380, 0xFF, 0x00, 0xFF),
        ("the window behind", 3, 1500, 500, 380, 0x00, 0xFF, 0xFF),
        ("the desktop", 0, 1800, 300, 500, 0xFF, 0xFF, 0x00),
    };

    internal static ScreenLayers MadeUpLayers()
    {
        List<WindowLayer> layers = WindowDepth.Layers(MadeUp, 0, 0, 1920, 1080);
        return new ScreenLayers(layers, layers.Select(l => (double)l.Level).ToArray(), WindowDepth.DesktopLevel(layers));
    }

    internal static List<Mark> MadeUpMarks()
    {
        ScreenLayers layers = MadeUpLayers();
        var marks = new List<Mark>();
        foreach (var b in Bars)
        {
            double level = b.Window == 0 ? layers.Desktop : layers.Windows.First(l => l.Id == b.Window).Level;
            marks.Add(new Mark(b.What, (b.X + 4) / 1920.0, (b.Y + b.Height / 2.0) / 1080, level, b.R, b.G, b.B));
        }
        return marks;
    }

    /// <summary>Screen [number]'s test picture with the made-up windows drawn on it, each with its bar.</summary>
    internal static byte[] Pattern(int number, int width, int height)
    {
        byte[] p = RenderTools.TestPattern(number, width, height);
        double sx = width / 1920.0, sy = height / 1080.0;
        void Fill(double x, double y, double w, double h, byte r, byte g, byte b)
        {
            int x0 = Math.Max((int)Math.Round(x * sx), 0), y0 = Math.Max((int)Math.Round(y * sy), 0);
            int x1 = Math.Min((int)Math.Round((x + w) * sx), width), y1 = Math.Min((int)Math.Round((y + h) * sy), height);
            for (int yy = y0; yy < y1; yy++)
            {
                for (int xx = x0; xx < x1; xx++)
                {
                    int o = (yy * width + xx) * 4;
                    p[o] = b; p[o + 1] = g; p[o + 2] = r; p[o + 3] = 255;
                }
            }
        }
        // Back to front, as a desktop is drawn.
        foreach (DeskWindow w in MadeUp.Reverse())
        {
            if (w.AlwaysOnTop)
            {
                Fill(w.X, w.Y, w.Width, w.Height, 0x20, 0x24, 0x2C);
            }
            else
            {
                bool front = w.Id == 2;
                Fill(w.X, w.Y, w.Width, w.Height, front ? (byte)0x50 : (byte)0x80, front ? (byte)0x60 : (byte)0x70, front ? (byte)0x80 : (byte)0x50);
                Fill(w.X + 2, w.Y + 2, w.Width - 4, 32, front ? (byte)0xC0 : (byte)0xD8, front ? (byte)0xCC : (byte)0xC4, front ? (byte)0xE4 : (byte)0xA0);
                Fill(w.X + 2, w.Y + 34, w.Width - 4, w.Height - 36, front ? (byte)0xE4 : (byte)0xF2, front ? (byte)0xEA : (byte)0xE6, front ? (byte)0xF6 : (byte)0xD0);
            }
            foreach (var b in Bars.Where(b => b.Window == w.Id)) Fill(b.X, b.Y, 8, b.Height, b.R, b.G, b.B);
        }
        foreach (var b in Bars.Where(b => b.Window == 0)) Fill(b.X, b.Y, 8, b.Height, b.R, b.G, b.B);
        return p;
    }

    // MARK: - Where each level was drawn

    /// <summary>
    /// For each of [marks] on the screen at [p]: where its bar should be in each eye's half of [picture] (two eyes
    /// side by side, blue, green, red, alpha), worked out here from the level alone, and where the bar was drawn
    /// (the middle of the pixels of its colour on that row, each counted by how near it is to that colour, so a
    /// pixel the bar half covers counts half). Prints a line for each. How many were found in both eyes, and how many
    /// of those were more than a pixel from their place.
    /// </summary>
    internal static (int Seen, int Wrong) Marks(string name, byte[] picture, int width, int height, Quat head, PanelPlacement p,
        RenderOptions look, IReadOnlyList<Mark> marks)
    {
        int eyeWidth = width / 2, seen = 0, wrong = 0;
        foreach (Mark m in marks)
        {
            double further = WindowDepth.Scale(m.Level, look.WindowDepth, p.Distance);
            Vec3 c = PanelCurve.Point(p, m.U - 0.5, 0.5 - m.V);
            var should = new double[2];
            var flat = new double[2];
            var drawn = new double?[2];
            bool inside = true;
            for (int eye = 0; eye < 2; eye++)
            {
                Mat4 vp = SpaceMath.Perspective(look.FovYDeg, (double)eyeWidth / height) * SpaceMath.View(head, eye == 0 ? -look.Ipd / 2 : look.Ipd / 2);
                (double X, double Y)? At(double times)
                {
                    Vec4f clip = vp * new Vec4f((float)(c.X * times), (float)(c.Y * times), (float)(c.Z * times), 1);
                    if (clip.W <= 0) return null;
                    return ((clip.X / clip.W + 1) / 2 * eyeWidth, (1 - clip.Y / clip.W) / 2 * height);
                }
                if (At(further) is not (double x, double y) || At(1) is not (double x0, _) || x < 0 || x >= eyeWidth || y < 0 || y >= height)
                {
                    inside = false;
                    break;
                }
                should[eye] = x;
                flat[eye] = x0;
                // The bar's pixels on that row, within 12 pixels of where it should be: any further and a pixel of another
                // window's edge that happens to be near the bar's colour is counted too.
                int row = (int)Math.Floor(y);
                double sum = 0, weight = 0;
                bool full = false;
                for (int ix = Math.Max((int)x - 12, 0); ix < Math.Min((int)x + 12, eyeWidth); ix++)
                {
                    int o = (row * width + eye * eyeWidth + ix) * 4;
                    int off = Math.Max(Math.Abs(picture[o + 2] - m.R), Math.Max(Math.Abs(picture[o + 1] - m.G), Math.Abs(picture[o] - m.B)));
                    if (off >= 128) continue;
                    full |= off < 40;
                    sum += (ix + 0.5) * (1 - off / 128.0);
                    weight += 1 - off / 128.0;
                }
                if (full) drawn[eye] = sum / weight;
            }
            string line = FormattableString.Invariant($"    {name}, {m.What}, level {m.Level:0.##} ({further:0.###} times further): ");
            if (!inside)
            {
                Console.WriteLine(line + "outside the picture");
                continue;
            }
            if (drawn[0] is not double left || drawn[1] is not double right)
            {
                Console.WriteLine(line + "its bar was not found in both eyes' pictures");
                continue;
            }
            seen++;
            double apart = (right - left) - (flat[1] - flat[0]), apartShould = (should[1] - should[0]) - (flat[1] - flat[0]);
            bool ok = Math.Abs(left - should[0]) <= 1 && Math.Abs(right - should[1]) <= 1 && Math.Abs(apart - apartShould) <= 0.75;
            if (!ok) wrong++;
            Console.WriteLine(line + FormattableString.Invariant(
                $"left eye should be at {should[0]:0.0}, drawn at {left:0.0}; right eye should be at {should[1]:0.0}, drawn at {right:0.0}; ")
                + FormattableString.Invariant($"{apart:0.0} px further apart between the eyes than at the screen's own distance (should be {apartShould:0.0})")
                + (ok ? "" : "  WRONG"));
        }
        return (seen, wrong);
    }

    // MARK: - --window-depth

    /// <summary>
    /// Depth between windows on this PC's own desktop, with no glasses.
    ///
    /// First the windows of each display as they would be cut, front first: each one's class, edges and level. No
    /// title is read or printed, and nothing that is on a screen.
    ///
    /// Then, for about five seconds, two small plain windows are opened at the top left of the main display, one over
    /// a corner of the other (they do not take the keyboard, and Windows may put them behind the window in use). That
    /// display is captured, drawn off screen as one floating screen in 3D with the depth at [amount], and the two
    /// windows are looked for in each eye's picture: they should be found in the order they are in, each drawn where
    /// its level says. With [outPath], the part of each eye's picture around the two windows is saved there (left
    /// eye, then right), and no more of the screen.
    ///
    /// Last, the same is drawn live for three seconds in a small ordinary window in that display's bottom right
    /// corner (960 x 270, two eyes side by side, not kept on top), with the drawing loop the glasses have: it asks
    /// for the windows before each frame. After a second the test window behind is brought in front of the other;
    /// the two should change levels, passing between them over a few frames.
    /// </summary>
    public static int Run(string? outPath, double amount = 1)
    {
        amount = Math.Clamp(amount, WindowDepth.AmountRange.LowerBound, WindowDepth.AmountRange.UpperBound);
        List<DisplayInfo> displays = Displays.List();
        DisplayInfo? main = displays.Find(d => d.Primary) ?? displays.FirstOrDefault();
        if (main == null)
        {
            Console.WriteLine("No display.");
            return 1;
        }
        List<DeskWindow> windows = DeskWindows.List();
        // How long reading them takes, once the first read has warmed it up: it is done about sixty times a second.
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 50; i++) DeskWindows.List();
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 50;
        Console.WriteLine(FormattableString.Invariant($"{windows.Count} windows that can be seen on the desktop, read in {ms:0.00} ms."));
        foreach (DisplayInfo d in displays)
        {
            List<WindowLayer> cut = WindowDepth.Layers(windows, d.X, d.Y, d.Width, d.Height);
            Console.WriteLine($"  {d.GdiName} {d.Width}x{d.Height} at {d.X},{d.Y}: {cut.Count} window(s) showing, the desktop at level {WindowDepth.DesktopLevel(cut)}");
            foreach (WindowLayer l in cut)
            {
                DeskWindow w = windows.First(x => x.Id == l.Id);
                Console.WriteLine(FormattableString.Invariant(
                    $"    level {l.Level}: {DeskWindows.Kind(l.Id)}, {w.Width:0}x{w.Height:0} at {w.X:0},{w.Y:0}{(w.AlwaysOnTop ? ", kept on top" : "")}{(w.Group != w.Id ? ", with its owner" : "")}"));
            }
        }

        using GpuDevice gpu = GpuDevice.ForDisplay(main);
        using var renderer = new Renderer(gpu);
        using var capture = new DisplayCapture(gpu, main);
        capture.Start();
        Window? behind = null, front = null;
        try
        {
            // Magenta on the front window and cyan on the one behind: colours a desktop seldom has.
            (byte R, byte G, byte B) frontBar = (0xFF, 0x00, 0xFF), behindBar = (0x00, 0xFF, 0xFF);
            behind = Plain("Pocket XR depth test, behind", 330, 230, 420, 280, 0xF2, 0xE6, 0xD0, behindBar);
            front = Plain("Pocket XR depth test, front", 150, 150, 300, 200, 0xE4, 0xEA, 0xF6, frontBar);
            // Until the capture has a picture with both windows in it.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Wait(0.7);
            while (capture.Texture == null && clock.Elapsed.TotalSeconds < 3) Wait(0.05);
            if (capture.Texture is not ID3D11ShaderResourceView texture)
            {
                Console.WriteLine($"No picture of {main.GdiName}{(capture.Error != null ? $": {capture.Error}" : "")}.");
                return 1;
            }
            long frontId = new WindowInteropHelper(front).Handle.ToInt64(), behindId = new WindowInteropHelper(behind).Handle.ToInt64();
            windows = DeskWindows.List();
            List<WindowLayer> layers = WindowDepth.Layers(windows, main.X, main.Y, main.Width, main.Height);
            int frontAt = layers.FindIndex(l => l.Id == frontId), behindAt = layers.FindIndex(l => l.Id == behindId);
            if (frontAt < 0 || behindAt < 0)
            {
                Console.WriteLine("The two test windows were not found among the desktop's windows.");
                return 1;
            }
            Console.WriteLine(FormattableString.Invariant(
                $"Test windows on {main.GdiName}: the front one is window {frontAt + 1} of {layers.Count} from the front at level {layers[frontAt].Level}, ")
                + $"the one behind is window {behindAt + 1} at level {layers[behindAt].Level}, the desktop at level {WindowDepth.DesktopLevel(layers)}.");

            (int shownWidth, int shownHeight) = capture.ShownSize ?? (main.Width, main.Height);
            PanelPlacement p = SpaceLayout.Arrange(ArrangeLayout.Row, new[] { (double)shownWidth / Math.Max(shownHeight, 1) },
                SpaceLayout.DefaultWidthDeg, SpaceLayout.DefaultDistance, 0)[0];
            renderer.Turns = new[] { capture.Rotation };
            renderer.Layers = new ScreenLayers?[] { new(layers, layers.Select(l => (double)l.Level).ToArray(), WindowDepth.DesktopLevel(layers)) };
            var look = new RenderOptions { EdgeFade = EdgeFade.Off, Glow = 0, WindowDepth = amount };
            const int width = 3840, height = 1080;
            var panels = new (PanelPlacement Placement, ID3D11ShaderResourceView? Texture)[] { (p, texture) };
            byte[] picture = RenderTools.DrawOffscreen(renderer, width, height, Quat.Identity, panels, look);

            Mark Middle(string what, long id, (byte R, byte G, byte B) bar)
            {
                WindowLayer l = layers.First(x => x.Id == id);
                DeskWindow w = windows.First(x => x.Id == id);
                return new Mark(what, (w.X + w.Width / 2 - main.X) / main.Width, (w.Y + w.Height / 2 - main.Y) / main.Height, l.Level, bar.R, bar.G, bar.B);
            }
            var marks = new[] { Middle("the front test window", frontId, frontBar), Middle("the test window behind", behindId, behindBar) };
            Console.WriteLine(FormattableString.Invariant($"Drawn as one floating screen in 3D, depth between windows at {amount:0.##}, on {gpu.AdapterName}:"));
            (int seen, int wrong) = Marks(main.GdiName, picture, width, height, Quat.Identity, p, look, marks);
            bool order = frontAt < behindAt && layers[frontAt].Level < layers[behindAt].Level;
            if (!order) Console.WriteLine("The front test window is not in front of the other in the list.");

            if (outPath != null) SaveAround(outPath, picture, width, height, p, look, layers[frontAt], layers[behindAt]);

            // Live: the levels the two test windows are drawn at, frame by frame.
            using var live = new WindowDepthLive();
            var screens = new[] { main };
            object gate = new();
            int frames = 0, between = 0;
            (double Front, double Behind) first = (-1, -1), last = (-1, -1);
            FrameInput Frame()
            {
                ScreenLayers?[] now = live.Frame(true, screens, 1);
                renderer.Layers = now;
                double f = -1, b = -1;
                if (now.Length > 0 && now[0] is ScreenLayers s)
                {
                    for (int i = 0; i < s.Windows.Count; i++)
                    {
                        if (s.Windows[i].Id == frontId) f = s.Levels[i];
                        if (s.Windows[i].Id == behindId) b = s.Levels[i];
                    }
                }
                lock (gate)
                {
                    frames++;
                    if (f >= 0 && b >= 0)
                    {
                        if (first.Front < 0) first = (f, b);
                        last = (f, b);
                        if (f != Math.Floor(f) || b != Math.Floor(b)) between++;
                    }
                }
                return new FrameInput(Quat.Identity, new (PanelPlacement Placement, ID3D11ShaderResourceView? Texture)[] { (p, capture.Texture) }, look);
            }
            string? lost = null;
            const double seconds = 3;
            long drawn;
            using (GlassesWindow window = GlassesWindow.Windowed(main.X + main.Width - 960 - 60, main.Y + main.Height - 270 - 120, 960, 270, renderer, Frame))
            {
                window.Lost += why => lost = why;
                Wait(1);
                // The window behind to the front of the ordinary windows: not moved, not resized, not given the keyboard.
                SetWindowPos(new IntPtr(behindId), IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
                Wait(seconds - 1);
                drawn = window.Frames;
            }
            bool swapped, moved;
            lock (gate)
            {
                swapped = first.Front >= 0 && first.Front < first.Behind && last.Front > last.Behind;
                moved = between > 0;
                Console.WriteLine(FormattableString.Invariant(
                    $"Live in a small window for {seconds:0} s: {drawn} frames ({drawn / seconds:0} a second), the windows asked for {frames} times and found changed {live.Changes} times. ")
                    + FormattableString.Invariant($"The test windows began at levels {first.Front:0.##} (front) and {first.Behind:0.##} (behind); with the one behind brought to the front they ended at {last.Front:0.##} and {last.Behind:0.##}, ")
                    + $"and were between levels for {between} frame(s)."
                    + (lost != null ? $" The window stopped by itself: {lost}." : "")
                    + (swapped ? "" : " They did not change places.") + (moved ? "" : " They jumped, not moved."));
            }
            return seen == marks.Length && wrong == 0 && order && lost == null && drawn > 0 && swapped && moved ? 0 : 1;
        }
        finally
        {
            front?.Close();
            behind?.Close();
        }
    }

    /// <summary>A plain window that does not take the keyboard: a ground of one colour and a bar of another down its middle.</summary>
    private static Window Plain(string title, double left, double top, double width, double height, byte r, byte g, byte b, (byte R, byte G, byte B) bar)
    {
        var grid = new Grid();
        grid.Children.Add(new Border
        {
            Width = 12, Background = new SolidColorBrush(Color.FromRgb(bar.R, bar.G, bar.B)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch,
        });
        var w = new Window
        {
            Title = title, Left = left, Top = top, Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(r, g, b)), Content = grid,
        };
        w.Show();
        return w;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>Lets this thread's windows draw and answer for [seconds].</summary>
    private static void Wait(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(seconds), DispatcherPriority.Normal, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    /// <summary>Saves the part of each eye's picture that has the two windows [a] and [b], and 24 pixels around: the left eye's, then the right's.</summary>
    private static void SaveAround(string outPath, byte[] picture, int width, int height, PanelPlacement p, RenderOptions look, WindowLayer a, WindowLayer b)
    {
        int eyeWidth = width / 2;
        double u0 = Math.Min(a.X0, b.X0), v0 = Math.Min(a.Y0, b.Y0), u1 = Math.Max(a.X1, b.X1), v1 = Math.Max(a.Y1, b.Y1);
        // The corners as the middle of the head sees them: each eye's picture is within a few pixels of that.
        Mat4 vp = SpaceMath.Perspective(look.FovYDeg, (double)eyeWidth / height) * SpaceMath.View(Quat.Identity, 0);
        (double X, double Y) At(double u, double v)
        {
            Vec3 c = PanelCurve.Point(p, u - 0.5, 0.5 - v);
            Vec4f clip = vp * new Vec4f((float)c.X, (float)c.Y, (float)c.Z, 1);
            return ((clip.X / clip.W + 1) / 2 * eyeWidth, (1 - clip.Y / clip.W) / 2 * height);
        }
        (double xa, double ya) = At(u0, v0);
        (double xb, double yb) = At(u1, v1);
        int x0 = Math.Clamp((int)xa - 24, 0, eyeWidth - 1), x1 = Math.Clamp((int)xb + 24, x0 + 1, eyeWidth);
        int y0 = Math.Clamp((int)ya - 24, 0, height - 1), y1 = Math.Clamp((int)yb + 24, y0 + 1, height);
        int w = x1 - x0, h = y1 - y0;
        const int gap = 8;
        var cut = new byte[(w * 2 + gap) * h * 4];
        for (int eye = 0; eye < 2; eye++)
        {
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(picture, ((y0 + y) * width + eye * eyeWidth + x0) * 4, cut, (y * (w * 2 + gap) + eye * (w + gap)) * 4, w * 4);
        }
        // The gap between the two is white, not see-through.
        for (int y = 0; y < h; y++)
        {
            for (int x = w; x < w + gap; x++)
            {
                int o = (y * (w * 2 + gap) + x) * 4;
                cut[o] = cut[o + 1] = cut[o + 2] = cut[o + 3] = 255;
            }
        }
        RenderTools.WritePng(outPath, cut, w * 2 + gap, h);
        Console.WriteLine($"{outPath}: {w}x{h} of each eye's picture, around the two test windows.");
    }
}
