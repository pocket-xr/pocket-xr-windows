using System;
using System.Collections.Generic;
using System.Linq;
using PocketXR.Core;
using PocketXR.Platform;
using Vortice.Direct3D11;

namespace PocketXR.Render;

/// <summary>
/// Everything that puts the Space on the glasses, as one thing the app can start and stop: the graphics device, the
/// renderer, one capture for each floating screen, and the window over the glasses' display with its drawing thread.
/// </summary>
public sealed class GlassesPicture : IDisposable
{
    private readonly GpuDevice gpu;
    private readonly Renderer renderer;
    private readonly List<DisplayCapture> captures = new();
    private readonly GlassesWindow window;
    private readonly Func<(Quat Head, PanelPlacement[] Panels, RenderOptions Options)> frame;
    private bool disposed;

    /// <summary>Depth between windows: each screen's windows, asked for on the drawing thread before each frame.</summary>
    private readonly WindowDepthLive windowDepth = new();
    private readonly List<DisplayInfo> screens = new();

    /// <summary>The glasses' display or the graphics card went away; the app looks at the displays again.</summary>
    public event Action? Lost;

    /// <summary>
    /// A floating screen's picture is another shape than it was laid out with (Windows turned it, or changed its size,
    /// and the layout has not caught up): the app reads the displays again. Raised on the drawing thread, once a change.
    /// </summary>
    public event Action? ShapeChanged;

    /// <summary>The last picture size (as on the desktop) told for each screen, so each change is told once.</summary>
    private (int Width, int Height)?[] told = Array.Empty<(int, int)?>();

    /// <summary>Frames drawn on the glasses a second.</summary>
    public double Fps => window.Fps;

    /// <summary>Screens captured and showing a picture.</summary>
    public int Capturing => captures.Count(c => c.Texture != null);

    /// <summary>One line on each capture, for the log and the Glasses report.</summary>
    public string Describe() => string.Join("; ", captures.Select((c, i) =>
        $"screen {i + 1}: {c.Size.Width}x{c.Size.Height}, {c.Fps:0} pictures a second{(c.CopiesThroughMemory ? ", copied through memory" : "")}{(c.Error != null ? $", {c.Error}" : "")}"));

    /// <summary>
    /// Covers [glasses] and draws [sources] (the floating screens, in order) as panels. [frame] is called on the
    /// drawing thread just before each frame for the head's pose, where each panel is, and how to draw.
    /// </summary>
    public GlassesPicture(DisplayInfo glasses, IReadOnlyList<DisplayInfo> sources,
        Func<(Quat Head, PanelPlacement[] Panels, RenderOptions Options)> frame)
    {
        this.frame = frame;
        gpu = GpuDevice.ForDisplay(glasses);
        renderer = new Renderer(gpu);
        try
        {
            foreach (DisplayInfo source in sources)
            {
                var capture = new DisplayCapture(gpu, source);
                capture.Start();
                captures.Add(capture);
                screens.Add(source);
            }
            window = new GlassesWindow(glasses, renderer, Frame);
            window.Lost += why =>
            {
                Log.P($"glasses picture: lost: {why}");
                Lost?.Invoke();
            };
        }
        catch
        {
            foreach (DisplayCapture c in captures) c.Dispose();
            renderer.Dispose();
            gpu.Dispose();
            throw;
        }
        Log.P($"glasses picture: drawing on {glasses.GdiName} with {gpu.AdapterName}, {captures.Count} screens captured");
    }

    private FrameInput Frame()
    {
        (Quat head, PanelPlacement[] panels, RenderOptions options) = frame();
        // Each panel the shape of the picture Windows gives now, not the shape it was laid out with: the layout
        // follows when the app hears of the change, and until then the picture is never squeezed into the old shape.
        var shown = new (int Width, int Height)?[panels.Length];
        for (int i = 0; i < panels.Length && i < captures.Count; i++) shown[i] = captures[i].Texture != null ? captures[i].ShownSize : null;
        panels = ScreenShape.Follow(panels, shown, out bool[] changed);
        if (told.Length != panels.Length) told = new (int, int)?[panels.Length];
        bool tell = false;
        for (int i = 0; i < panels.Length; i++)
        {
            if (!changed[i])
            {
                told[i] = null;
                continue;
            }
            if (told[i] == shown[i]) continue;
            told[i] = shown[i];
            tell = true;
            Log.P($"glasses picture: screen {i + 1} is {shown[i]!.Value.Width}x{shown[i]!.Value.Height} in Windows now, not the shape it was laid out with; drawn as Windows has it, and the layout read again");
        }
        if (tell) ShapeChanged?.Invoke();
        var paired = new (PanelPlacement Placement, ID3D11ShaderResourceView? Texture)[panels.Length];
        var turns = new int[panels.Length];
        for (int i = 0; i < panels.Length && i < captures.Count; i++) turns[i] = captures[i].Rotation;
        renderer.Turns = turns;
        // Depth between windows is drawn only with two eyes' pictures (not in 2D, nor in Steady mode's one picture).
        // The window is still being made when the first frame is asked for.
        GlassesWindow? onGlasses = window;
        (int width, int height) = onGlasses?.Size ?? (0, 0);
        renderer.Layers = windowDepth.Frame(options.WindowDepth > 0 && !options.Mono && GlassesOptics.IsSideBySide(width, height), screens, panels.Length);
        for (int i = 0; i < panels.Length; i++)
            paired[i] = (panels[i], i < captures.Count ? captures[i].Texture : null);
        return new FrameInput(head, paired, options);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        window.Dispose();
        windowDepth.Dispose();
        foreach (DisplayCapture c in captures) c.Dispose();
        renderer.Dispose();
        gpu.Dispose();
    }
}
