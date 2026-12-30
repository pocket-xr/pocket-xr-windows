using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PocketXR.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace PocketXR.Render;

/// <summary>
/// Draws the Space on the glasses: each screen a textured panel (flat or bent round the head), seen from the head's
/// pose, once per eye in 3D side by side (each half of a 3840x1080 picture), else once. Corners are rounded and the
/// focused screen carries a rim of light. Then Pocket XR's edge fade, so panels end in black (the glasses show black
/// as see-through) rather than at a hard line.
///
/// With Depth between windows (WindowDepth), in 3D, a screen is drawn in several passes: the desktop, then its
/// windows from the back to the front (those next to each other in that order and at one level together), every
/// pass the same picture cut to its windows and drawn as far behind the screen as their level says.
/// </summary>
public sealed class Renderer : IDisposable
{
    public GpuDevice Gpu { get; }
    private readonly ID3D11VertexShader panelVertex;
    private readonly ID3D11PixelShader panelFragment;
    private readonly ID3D11InputLayout panelLayout;
    private readonly ID3D11VertexShader layerVertex;
    private readonly ID3D11PixelShader layerFragment;
    private readonly ID3D11Buffer layerUniforms;
    private readonly float[] layerEdges = new float[4 * WindowDepth.MaxLayers];
    private readonly ID3D11VertexShader fadeVertex;
    private readonly ID3D11PixelShader fadeFragment;
    private readonly ID3D11Buffer panelUniforms;
    private readonly ID3D11Buffer fadeUniforms;
    private readonly ID3D11BlendState blend;
    private readonly ID3D11SamplerState sampler;
    private readonly ID3D11RasterizerState raster;
    /// <summary>Each placement's mesh, made once and kept until the placement changes.</summary>
    private readonly Dictionary<PanelPlacement, Mesh> meshes = new();

    private readonly record struct Mesh(ID3D11Buffer Buffer, int Count);

    [StructLayout(LayoutKind.Sequential)]
    private struct PanelUniforms
    {
        public Mat4 Mvp;
        public Vec4f Tint; // shown where there is no picture yet
        public Vec4f Glow; // the rim's colour, alpha its strength
        public Vec2f Size; // the panel's size in its own pixels, for the corners and the rim
        public float HasTexture;
        public float Brightness;
        /// <summary>
        /// Depth between windows, for one pass: how many times further from the head than the screen it is drawn;
        /// the first and the last of the windows it draws (both WindowDepth.MaxLayers for the desktop behind them
        /// all); and how far under a window in front this level can show, as a part of the screen's width.
        /// </summary>
        public Vec4f Layer;
        /// <summary>The part of the screen the pass's windows are within (left, top, right, bottom, 0 to 1): no more is drawn.</summary>
        public Vec4f Cut;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FadeUniforms
    {
        public Vec2f Size; // the eye's viewport, pixels
        public Vec2f Pad;
        public Vec4f Edges; // fade widths, pixels: left, right, top, bottom
    }

    /// <summary>
    /// How each panel's picture is turned, by panel: DXGI's rotation (1 upright, 2, 3 and 4 quarter turns). A screen
    /// whose panel is mounted turned (the Steam Deck's) is captured as the panel is wired; the picture is turned back
    /// when it is drawn. Anything else, or a missing entry, is upright.
    /// </summary>
    public int[] Turns = Array.Empty<int>();

    /// <summary>
    /// Each panel's windows, by panel, for Depth between windows: drawn only in 3D and with RenderOptions.WindowDepth
    /// above 0. Null, a missing entry, or no windows draws that screen as one picture, as without it.
    /// </summary>
    public ScreenLayers?[] Layers = Array.Empty<ScreenLayers?>();

    /// <summary>Makes the pipelines on [gpu]. Throws when the shaders do not compile or the device is gone.</summary>
    public Renderer(GpuDevice gpu)
    {
        Gpu = gpu;
        ID3D11Device device = gpu.Device;
        using (Blob vs = GpuDevice.Compile(ShaderSource, "panelVertex", "vs_4_0", "panel"))
        using (Blob ps = GpuDevice.Compile(ShaderSource, "panelFragment", "ps_4_0", "panel"))
        {
            panelVertex = device.CreateVertexShader(vs);
            panelFragment = device.CreatePixelShader(ps);
            panelLayout = device.CreateInputLayout(new[]
            {
                new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
                new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 12, 0),
            }, vs);
        }
        using (Blob vs = GpuDevice.Compile(ShaderSource, "layerVertex", "vs_4_0", "layer"))
        using (Blob ps = GpuDevice.Compile(ShaderSource, "layerFragment", "ps_4_0", "layer"))
        {
            layerVertex = device.CreateVertexShader(vs);
            layerFragment = device.CreatePixelShader(ps);
        }
        using (Blob vs = GpuDevice.Compile(ShaderSource, "fadeVertex", "vs_4_0", "fade"))
        using (Blob ps = GpuDevice.Compile(ShaderSource, "fadeFragment", "ps_4_0", "fade"))
        {
            fadeVertex = device.CreateVertexShader(vs);
            fadeFragment = device.CreatePixelShader(ps);
        }
        panelUniforms = device.CreateBuffer((uint)Marshal.SizeOf<PanelUniforms>(), BindFlags.ConstantBuffer);
        fadeUniforms = device.CreateBuffer((uint)Marshal.SizeOf<FadeUniforms>(), BindFlags.ConstantBuffer);
        layerUniforms = device.CreateBuffer((uint)(layerEdges.Length * sizeof(float)), BindFlags.ConstantBuffer);

        // Corners are cut with alpha, over the black behind.
        var b = new BlendDescription();
        b.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.SourceAlpha,
            DestinationBlend = Blend.InverseSourceAlpha,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One,
            DestinationBlendAlpha = Blend.InverseSourceAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        blend = device.CreateBlendState(b);
        sampler = device.CreateSamplerState(new SamplerDescription(
            Filter.MinMagLinearMipPoint, TextureAddressMode.Clamp, 0f, 1, ComparisonFunction.Never, 0f, float.MaxValue));
        raster = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
    }

    /// <summary>The placement's mesh as a buffer of x, y, z, u, v per vertex (a triangle strip in head-centred space).</summary>
    private Mesh? MeshFor(PanelPlacement placement)
    {
        if (meshes.TryGetValue(placement, out Mesh m)) return m;
        // A change of layout leaves the old meshes unused; they are few, but not kept for ever.
        if (meshes.Count > 24) ForgetMeshes();
        PanelVertex[] vertices = placement.Mesh(columns: placement.Curve > 0 ? 64 : 1);
        if (vertices.Length == 0) return null;
        var floats = new float[vertices.Length * 5];
        for (int i = 0; i < vertices.Length; i++)
        {
            PanelVertex v = vertices[i];
            floats[i * 5] = v.Position.X;
            floats[i * 5 + 1] = v.Position.Y;
            floats[i * 5 + 2] = v.Position.Z;
            floats[i * 5 + 3] = v.Uv.X;
            floats[i * 5 + 4] = v.Uv.Y;
        }
        ID3D11Buffer buffer = Gpu.Device.CreateBuffer(floats, BindFlags.VertexBuffer, ResourceUsage.Immutable);
        m = new Mesh(buffer, vertices.Length);
        meshes[placement] = m;
        return m;
    }

    private void ForgetMeshes()
    {
        foreach (Mesh m in meshes.Values) m.Buffer.Dispose();
        meshes.Clear();
    }

    /// <summary>
    /// One frame into [target] ([width] by [height] pixels): [panels] seen from [head]. It clears the target to
    /// black, draws, and leaves the device context with no state set; showing the frame is the caller's part.
    /// </summary>
    public void Draw(ID3D11RenderTargetView target, int width, int height, Quat head,
        IReadOnlyList<(PanelPlacement Placement, ID3D11ShaderResourceView? Texture)> panels, RenderOptions options)
    {
        int w = width, h = height;
        if (w <= 0 || h <= 0) return;
        bool sbs = !options.Mono && GlassesOptics.IsSideBySide(width: w, height: h);
        // Depth between windows is seen by the two eyes' pictures differing: with one picture there is nothing to see.
        bool depth = sbs && options.WindowDepth > 0;
        using GpuDevice.Held held = Gpu.Hold();
        ID3D11DeviceContext ctx = Gpu.Context;
        ctx.ClearRenderTargetView(target, new Color4(0f, 0f, 0f, 1f));
        ctx.OMSetRenderTargets(target);
        ctx.OMSetBlendState(blend);
        ctx.RSSetState(raster);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        ctx.PSSetSampler(0, sampler);
        var fade = EdgeFadeLook.Widths(options.EdgeFadeAmount);
        // Each eye: its offset in metres (right positive), its viewport x and width, and which side is the outer one.
        (double EyeX, int Vx, int Vw, bool LeftOuter, bool RightOuter)[] eyes = sbs
            ? new[] { (-options.Ipd / 2, 0, w / 2, true, false), (options.Ipd / 2, w / 2, w / 2, false, true) }
            : new[] { (0.0, 0, w, true, true) };
        foreach (var (eyeX, vx, vw, leftOuter, rightOuter) in eyes)
        {
            ctx.RSSetViewport(vx, 0, vw, h, 0f, 1f);
            Mat4 proj = SpaceMath.Perspective(fovYDeg: options.FovYDeg, aspect: (double)vw / (double)h);
            Mat4 view = SpaceMath.View(head: head, eyeX: eyeX);
            Mat4 vp = proj * view;
            ctx.IASetInputLayout(panelLayout);
            ctx.VSSetShader(panelVertex);
            ctx.PSSetShader(panelFragment);
            ctx.VSSetConstantBuffer(1, panelUniforms);
            ctx.PSSetConstantBuffer(1, panelUniforms);
            ctx.VSSetConstantBuffer(2, layerUniforms);
            ctx.PSSetConstantBuffer(2, layerUniforms);
            for (int index = 0; index < panels.Count; index++)
            {
                (PanelPlacement placement, ID3D11ShaderResourceView? texture) = panels[index];
                if (MeshFor(placement) is not Mesh mesh) continue;
                ScreenLayers? layers = depth && texture != null && index < Layers.Length ? Layers[index] : null;
                int windows = layers == null ? 0 : Math.Min(Math.Min(layers.Windows.Count, layers.Levels.Count), WindowDepth.MaxLayers);
                bool lit = options.Focused == index && options.Glow > 0 && panels.Count > 1;
                LookColor g = options.GlowColor;
                var u = new PanelUniforms
                {
                    Mvp = vp,
                    Tint = new Vec4f(0.12f, 0.14f, 0.19f, 1), // Pocket XR's raised glass, a placeholder until the first frame
                    Glow = new Vec4f((float)g.R, (float)g.G, (float)g.B, lit ? (float)options.Glow : 0),
                    // The panel's own pixels: 1080 high, so the corner and the rim are the same size on every screen.
                    Size = new Vec2f((float)(1080 * placement.Aspect), 1080),
                    // 0 no picture yet; else how the captured screen is turned (DXGI's 1 upright, 2 a quarter turn, 3 half, 4 three quarters).
                    HasTexture = texture == null ? 0 : index < Turns.Length && Turns[index] is >= 2 and <= 4 ? Turns[index] : 1,
                    Brightness = (float)options.Brightness,
                };
                ctx.IASetVertexBuffer(0, mesh.Buffer, 20, 0);
                ctx.PSSetShaderResource(0, texture!);
                if (windows == 0)
                {
                    ctx.UpdateSubresource(in u, panelUniforms);
                    ctx.Draw((uint)mesh.Count, 0);
                    continue;
                }
                // Each window's edges on the screen. An edge at the screen's own edge is put well past it, so the
                // screen's edge stays the panel's (its rounded corners, drawn as ever) and is not cut a second time.
                Array.Clear(layerEdges);
                for (int k = 0; k < windows; k++)
                {
                    WindowLayer l = layers!.Windows[k];
                    layerEdges[k * 4] = l.X0 <= 0 ? -1 : (float)l.X0;
                    layerEdges[k * 4 + 1] = l.Y0 <= 0 ? -1 : (float)l.Y0;
                    layerEdges[k * 4 + 2] = l.X1 >= 1 ? 2 : (float)l.X1;
                    layerEdges[k * 4 + 3] = l.Y1 >= 1 ? 2 : (float)l.Y1;
                }
                ctx.UpdateSubresource(layerEdges, layerUniforms);
                ctx.VSSetShader(layerVertex);
                ctx.PSSetShader(layerFragment);
                void Pass(double level, int first, int last, Vec4f cut)
                {
                    double further = WindowDepth.Scale(level, options.WindowDepth, placement.Distance);
                    // How far this level can be seen under the edge of a window at the screen's own distance: an eye is
                    // half the eye distance from the middle, and sees the level moved by that much less its nearer
                    // share of it. Half as much again for a curved or turned screen, and two pixels for the soft edge.
                    double reach = 1.5 * options.Ipd / 2 * (1 - 1 / further) / Math.Max(placement.SizeMetres.X, 1e-6) + 2.0 / u.Size.X;
                    u.Layer = new Vec4f((float)further, first, last, (float)reach);
                    u.Cut = cut;
                    ctx.UpdateSubresource(in u, panelUniforms);
                    ctx.Draw((uint)mesh.Count, 0);
                }
                // The desktop first, then the windows from the back to the front, so each is drawn over what is behind
                // it. Windows next to each other in that order and at one level (a window and the taskbar, a dialog
                // and its owner) are one pass: they are one flat picture, and nothing shows where they meet.
                Pass(layers!.Desktop, WindowDepth.MaxLayers, WindowDepth.MaxLayers, new Vec4f(-1, -1, 2, 2));
                for (int last = windows - 1; last >= 0;)
                {
                    int first = last;
                    while (first > 0 && layers.Levels[first - 1] == layers.Levels[last]) first--;
                    var cut = new Vec4f(2, 2, -1, -1);
                    for (int k = first; k <= last; k++)
                    {
                        cut = new Vec4f(Math.Min(cut.X, layerEdges[k * 4]), Math.Min(cut.Y, layerEdges[k * 4 + 1]),
                            Math.Max(cut.Z, layerEdges[k * 4 + 2]), Math.Max(cut.W, layerEdges[k * 4 + 3]));
                    }
                    Pass(layers.Levels[last], first, last, cut);
                    last = first - 1;
                }
                ctx.VSSetShader(panelVertex);
                ctx.PSSetShader(panelFragment);
            }
            if (options.EdgeFadeAmount > 0)
            {
                // The widths are for a 1920 wide eye.
                float k = (float)vw / 1920;
                float l = (float)(leftOuter ? fade.Outer : fade.Inner) * k;
                float r = (float)(rightOuter ? fade.Outer : fade.Inner) * k;
                float v = (float)fade.Vertical * k;
                var f = new FadeUniforms { Size = new Vec2f(vw, h), Edges = new Vec4f(l, r, v, v) };
                ctx.UpdateSubresource(in f, fadeUniforms);
                ctx.IASetInputLayout(null!);
                ctx.VSSetShader(fadeVertex);
                ctx.PSSetShader(fadeFragment);
                ctx.PSSetConstantBuffer(0, fadeUniforms);
                ctx.Draw(4, 0);
            }
        }
        // Nothing stays bound: a capture may write its texture next, and the window may resize its buffers.
        ctx.ClearState();
    }

    public void Dispose()
    {
        ForgetMeshes();
        raster.Dispose();
        sampler.Dispose();
        blend.Dispose();
        fadeUniforms.Dispose();
        layerUniforms.Dispose();
        panelUniforms.Dispose();
        layerFragment.Dispose();
        layerVertex.Dispose();
        fadeFragment.Dispose();
        fadeVertex.Dispose();
        panelLayout.Dispose();
        panelFragment.Dispose();
        panelVertex.Dispose();
    }

    /// <summary>
    /// The Mac's Metal shaders in HLSL, one for one. Direct3D's clip space (z 0 to 1, y up) and texture origin (top
    /// left) are Metal's, and a cbuffer's float4x4 is column-major as Mat4 is, so the matrices and uv are unchanged.
    /// </summary>
    public const string ShaderSource = @"
struct PanelVertexIn { float3 position : POSITION; float2 uv : TEXCOORD0; };
cbuffer PanelUniforms : register(b1) {
    float4x4 mvp; float4 tint; float4 glow; float2 size; float hasTexture; float brightness; float4 layer; float4 cut;
};
struct PanelOut { float4 position : SV_Position; float2 uv : TEXCOORD0; };
Texture2D tex : register(t0);
SamplerState s : register(s0);

// The mesh is already in head-centred space; the picture's top left is uv (0, 0).
PanelOut panelVertex(PanelVertexIn v) {
    PanelOut o;
    o.position = mul(mvp, float4(v.position, 1.0));
    o.uv = v.uv;
    return o;
}

// Distance in the panel's pixels from the inside of a rounded rectangle's edge: negative inside.
static float roundedBox(float2 p, float2 halfSize, float radius) {
    float2 q = abs(p) - halfSize + radius;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

// The panel at the point [uv] of the screen, showing the picture's point [at] (the same point, but for Depth between
// windows), its light times [shade].
static float4 panelPixel(float2 uv, float2 at, float shade) {
    float2 p = (uv - 0.5) * size;
    float d = roundedBox(p, size * 0.5, 22.0);
    // Smooth over about a pixel and a half of the panel, whatever its size on the display.
    float edge = max(fwidth(d), 0.75);
    float alpha = 1.0 - smoothstep(-edge, edge, d);
    // A screen captured as its panel is wired is turned back here (DXGI_MODE_ROTATION: 2 a quarter turn, 3 half, 4
    // three quarters): the picture's own uv for the point of the screen as it stands.
    float2 t = at;
    if (hasTexture > 1.5 && hasTexture < 2.5) t = float2(at.y, 1.0 - at.x);
    else if (hasTexture > 2.5 && hasTexture < 3.5) t = 1.0 - at;
    else if (hasTexture > 3.5) t = float2(1.0 - at.y, at.x);
    float3 colour = hasTexture < 0.5 ? tint.rgb : tex.Sample(s, t).rgb * brightness * shade;
    // The focused screen: a thin rim of light at the edge, and a soft fall of it inward.
    float inside = max(-d, 0.0);
    float rim = (1.0 - smoothstep(2.0, 5.0, inside)) * 0.9 + exp(-inside / 26.0) * 0.28;
    colour = lerp(colour, glow.rgb, saturate(rim * glow.a));
    return float4(colour, alpha);
}

float4 panelFragment(PanelOut i) : SV_Target {
    return panelPixel(i.uv, i.uv, 1.0);
}

// Depth between windows (Windows only; the Mac has no such pass yet). The screen's windows, front first: each one's
// edges on the screen as left, top, right, bottom, 0 to 1 (all 0 past the last). [layer] and [cut] say which of them
// this pass draws (see PanelUniforms).
cbuffer LayerUniforms : register(b2) { float4 windows[12]; };
struct LayerOut { float4 position : SV_Position; float2 uv : TEXCOORD0; float4 within : SV_ClipDistance0; };

// The same mesh, as many times further from the head (the origin) as the pass's level says: from the middle of the
// head it covers what it covered, and each eye, a little to one side, sees it shifted. Nothing is drawn outside the
// part of the screen the pass's windows are within, but for three of the panel's pixels for the soft edge.
LayerOut layerVertex(PanelVertexIn v) {
    LayerOut o;
    o.position = mul(mvp, float4(v.position * layer.x, 1.0));
    o.uv = v.uv;
    float2 over = 3.0 / size;
    o.within = float4(v.uv - cut.xy + over, cut.zw + over - v.uv);
    return o;
}

// The front-most window that has the point [at] of the screen: 12 for none (the desktop shows there).
static float windowAt(float2 at) {
    float top = 12.0;
    for (int k = 11; k >= 0; k--) {
        float4 r = windows[k];
        if (at.x >= r.x && at.x < r.z && at.y >= r.y && at.y < r.w) top = k;
    }
    return top;
}

float4 layerFragment(PanelOut i) : SV_Target {
    float first = layer.y, last = layer.z;
    bool desktop = first > 11.5;
    // The front-most window at this point of the screen, and how much of this pixel the pass's own windows cover:
    // each window all of it inside, none outside, and half at its edge, added up, so two windows that meet cover
    // the pixels along their meeting whole.
    float2 perPixel = max(fwidth(i.uv), 0.000001);
    // How near the edge of a window in front this level's picture may be read: a little over half a pixel of the
    // picture (the screen as it stands, so a picture captured turned has its sides the other way round). Read any
    // nearer, some of that window's picture comes with it, and a dark window behind a light one had a light line
    // down its edge (seen in a picture of a Mac's desktop drawn this way, 7 Dec 2026).
    float2 texels;
    tex.GetDimensions(texels.x, texels.y);
    if ((hasTexture > 1.5 && hasTexture < 2.5) || hasTexture > 3.5) texels = texels.yx;
    float2 clear = 0.6 / max(texels, 1.0);
    float top = 12.0;
    float cover = desktop ? 1.0 : 0.0;
    float2 at = i.uv;
    for (int k = 11; k >= 0; k--) {
        float4 r = windows[k];
        float2 low = i.uv - r.xy, high = r.zw - i.uv;
        if (low.x >= 0.0 && high.x > 0.0 && low.y >= 0.0 && high.y > 0.0) top = k;
        float2 inside = min(low, high) / perPixel;
        if (k >= first && k <= last) cover += saturate(min(inside.x, inside.y) + 0.5);
        if (k < first) {
            // A window in front, right beside this point: the picture is read from a little further off it.
            bool level = low.y > 0.0 && high.y > 0.0, upright = low.x > 0.0 && high.x > 0.0;
            if (level && low.x < 0.0 && low.x > -clear.x) at.x = r.x - clear.x;
            if (level && high.x <= 0.0 && high.x > -clear.x) at.x = r.z + clear.x;
            if (upright && low.y < 0.0 && low.y > -clear.y) at.y = r.y - clear.y;
            if (upright && high.y <= 0.0 && high.y > -clear.y) at.y = r.w + clear.y;
        }
    }
    cover = saturate(cover);
    float shade = 1.0;
    if (top < first) {
        // This point of the picture belongs to a window in front, so what this level has here was never captured.
        // An eye can still see a little way under that window's edge. Where this level shows just outside that
        // edge, its picture there is carried on under the edge as in a mirror (the picture as far outside the edge
        // as this point is inside it: carrying on the edge's own pixels drew a streak from every letter there),
        // darker the further under, and fading out before as far under as an eye could ever see; anywhere else
        // nothing is drawn.
        float4 r = windows[(int)min(top, 11.0)];
        at = i.uv;
        float2 low = at - r.xy, high = r.zw - at;
        float2 under = min(low, high) / (layer.w * float2(1.0, size.x / size.y));
        float2 px = max(1.5 / size, clear);
        float2 outside = at;
        if (under.x <= under.y) {
            outside.x = low.x < high.x ? r.x - px.x : r.z + px.x;
            at.x = low.x < high.x ? r.x - low.x - px.x : r.z + high.x + px.x;
        } else {
            outside.y = low.y < high.y ? r.y - px.y : r.w + px.y;
            at.y = low.y < high.y ? r.y - low.y - px.y : r.w + high.y + px.y;
        }
        float there = windowAt(outside);
        bool own = desktop ? there > 11.5 : (there >= first && there <= last);
        float deep = min(under.x, under.y);
        shade = lerp(1.0, 0.5, saturate(deep));
        cover *= own ? saturate((1.0 - deep) * 4.0) : 0.0;
    }
    float4 colour = panelPixel(i.uv, at, shade);
    return float4(colour.rgb, colour.a * cover);
}

cbuffer FadeUniforms : register(b0) { float2 fadeSize; float2 fadePad; float4 fadeEdges; };
struct FadeOut { float4 position : SV_Position; float2 uv : TEXCOORD0; };

FadeOut fadeVertex(uint vid : SV_VertexID) {
    float2 corners[4] = { float2(-1, -1), float2(1, -1), float2(-1, 1), float2(1, 1) };
    FadeOut o;
    o.position = float4(corners[vid], 0.0, 1.0);
    o.uv = float2((corners[vid].x + 1) * 0.5, (1 - corners[vid].y) * 0.5);
    return o;
}

// Black, more opaque toward each edge of the eye's picture (Pocket XR's edge fade).
float4 fadeFragment(FadeOut i) : SV_Target {
    float2 p = i.uv * fadeSize;
    float a = 0.0;
    a = max(a, 1.0 - saturate(p.x / max(fadeEdges.x, 0.001)));
    a = max(a, 1.0 - saturate((fadeSize.x - p.x) / max(fadeEdges.y, 0.001)));
    a = max(a, 1.0 - saturate(p.y / max(fadeEdges.z, 0.001)));
    a = max(a, 1.0 - saturate((fadeSize.y - p.y) / max(fadeEdges.w, 0.001)));
    return float4(0.0, 0.0, 0.0, a);
}
";
}
