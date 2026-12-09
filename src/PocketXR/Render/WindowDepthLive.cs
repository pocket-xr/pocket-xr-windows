using System;
using System.Collections.Generic;
using PocketXR.Core;
using PocketXR.Platform;

namespace PocketXR.Render;

/// <summary>
/// Depth between windows (WindowDepth) while the Space is drawn: asked once a frame, on the drawing thread, for each
/// screen's windows and the level each is drawn at now. The desktop's windows are watched only while it is wanted
/// (the setting on, and two eyes' pictures to show it in); each screen's are cut out again only when a window
/// moved, opened, closed or changed place in the order; and a window that changed level moves there over a moment.
/// </summary>
public sealed class WindowDepthLive : IDisposable
{
    private DeskWindowWatch? watch;
    private IReadOnlyList<DeskWindow>? cut;
    private List<WindowLayer>[] layers = Array.Empty<List<WindowLayer>>();
    private WindowDepthLevels[] levels = Array.Empty<WindowDepthLevels>();
    private long stepped;

    /// <summary>How many times the windows were found changed and cut out again since it was last turned on.</summary>
    public int Changes { get; private set; }

    /// <summary>
    /// The windows of each of [screens] (the displays the panels show, in the panels' order), for [panels] panels.
    /// Nothing, and nothing looked at, while not [wanted].
    /// </summary>
    public ScreenLayers?[] Frame(bool wanted, IReadOnlyList<DisplayInfo> screens, int panels)
    {
        if (!wanted)
        {
            if (watch != null)
            {
                watch.Dispose();
                watch = null;
                cut = null;
                Log.P("depth between windows: off, the desktop's windows are no longer looked at");
            }
            return Array.Empty<ScreenLayers?>();
        }
        if (watch == null)
        {
            watch = new DeskWindowWatch();
            Changes = 0;
            Log.P($"depth between windows: on, {watch.Now.Count} windows to be seen on the desktop");
        }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // No more than a quarter of a second at once: after a pause the windows do not jump.
        double seconds = cut == null ? 0 : Math.Min((now - stepped) / (double)System.Diagnostics.Stopwatch.Frequency, 0.25);
        stepped = now;
        IReadOnlyList<DeskWindow> windows = watch.Now;
        if (!ReferenceEquals(windows, cut) || layers.Length != screens.Count)
        {
            // The levels each screen's windows are drawn at are kept, so a window that changed level moves there.
            if (layers.Length != screens.Count)
            {
                layers = new List<WindowLayer>[screens.Count];
                levels = new WindowDepthLevels[screens.Count];
                for (int i = 0; i < screens.Count; i++) levels[i] = new WindowDepthLevels();
            }
            for (int i = 0; i < screens.Count; i++)
            {
                DisplayInfo d = screens[i];
                layers[i] = WindowDepth.Layers(windows, d.X, d.Y, d.Width, d.Height);
            }
            if (cut != null) Changes++;
            cut = windows;
        }
        var result = new ScreenLayers?[panels];
        for (int i = 0; i < panels && i < screens.Count; i++)
        {
            (double[] at, double desktop) = levels[i].Step(layers[i], seconds);
            result[i] = new ScreenLayers(layers[i], at, desktop);
        }
        return result;
    }

    public void Dispose()
    {
        watch?.Dispose();
        watch = null;
    }
}
