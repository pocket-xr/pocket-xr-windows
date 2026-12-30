using System.Collections.Generic;
using PocketXR.Core;

namespace PocketXR.Render;

/// <summary>How one frame is to look, from the settings.</summary>
public sealed record RenderOptions
{
    /// <summary>Each eye's vertical field of view, degrees.</summary>
    public double FovYDeg { get; init; } = 38.0;
    /// <summary>The eyes' distance apart, metres.</summary>
    public double Ipd { get; init; } = 0.063;
    /// <summary>The screens' brightness, 0.3 to 1.</summary>
    public double Brightness { get; init; } = 1.0;
    /// <summary>The focused screen's outline, 0 off to 1, and its colour.</summary>
    public double Glow { get; init; } = 1.0;
    public LookColor GlowColor { get; init; } = Look.Accent;
    /// <summary>Which screen is focused (the one the pointer is on), null for none.</summary>
    public int? Focused { get; init; }
    /// <summary>The fade to black at the edges, 0 off to 1 (EdgeFade).</summary>
    public double EdgeFadeAmount { get; init; } = EdgeFade.Default;
    /// <summary>
    /// One picture across the whole display even when it is 3840x1080: Steady mode, where the glasses show that
    /// picture as one wide flat canvas (Ultrawide), not as a left and a right eye.
    /// </summary>
    public bool Mono { get; init; }
    /// <summary>
    /// Depth between windows (WindowDepth): 0 for off, else how much, 0.1 to 1. Drawn only with two eyes' pictures,
    /// and only for the screens the renderer has been given the windows of (Renderer.Layers).
    /// </summary>
    public double WindowDepth { get; init; }
}

/// <summary>
/// One screen's windows for Depth between windows: [Windows] front first, as WindowDepth.Layers gives them; the level
/// each is drawn at now, in the same order (not whole while a window is on its way to a new level); and the desktop's.
/// </summary>
public sealed record ScreenLayers(IReadOnlyList<WindowLayer> Windows, IReadOnlyList<double> Levels, double Desktop);
