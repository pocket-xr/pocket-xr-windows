using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>
/// The windows on the desktop as Windows has them now, front first, for Depth between windows (WindowDepth): where
/// each one is and which is in front of which. Only that is read: no titles, and nothing from inside a window.
/// </summary>
public static class DeskWindows
{
    private const int GwlExStyle = -20;
    private const long ExTopmost = 0x8, ExTransparent = 0x20, ExLayered = 0x80000;
    private const int DwmExtendedFrameBounds = 9, DwmCloaked = 14;
    private const uint GaRootOwner = 3, LwaAlpha = 2;

    /// <summary>
    /// The windows that can be seen, front first, in the desktop's own pixels (as DisplayInfo has the displays).
    ///
    /// Left out: hidden and minimised windows, those Windows keeps out of sight (another virtual desktop, an app that
    /// is suspended: DWM calls them cloaked), windows the pointer passes through (overlays, which sit over everything
    /// and are no window to be behind), wholly see-through ones, and the desktop itself (Progman and WorkerW: it is
    /// the level behind every window). A window's edges are the ones DWM draws, without the unseen border a window
    /// is resized by. A window marked "always on top" (the taskbar, menus, the Start menu) is said to be so.
    ///
    /// Walked with FindWindowEx, which goes down the desktop's windows in their order front to back and also gives the
    /// Start menu and its like, which EnumWindows leaves out. Seen on a PC with 750 windows, 20 of them to be seen
    /// (6 Dec 2026): the walk takes about half a millisecond.
    /// </summary>
    public static List<DeskWindow> List()
    {
        var windows = new List<DeskWindow>();
        var seen = new HashSet<IntPtr>();
        var name = new char[64];
        // A window made or closed while walking can send the walk round again: no window is taken twice.
        for (IntPtr h = FindWindowExW(IntPtr.Zero, IntPtr.Zero, null, null); h != IntPtr.Zero && seen.Count < 4096 && seen.Add(h);
            h = FindWindowExW(IntPtr.Zero, h, null, null))
        {
            if (!IsWindowVisible(h) || IsIconic(h)) continue;
            long ex = GetWindowLongPtrW(h, GwlExStyle).ToInt64();
            if ((ex & ExTransparent) != 0) continue;
            if (DwmGetWindowAttribute(h, DwmCloaked, out int cloaked, 4) == 0 && cloaked != 0) continue;
            if ((ex & ExLayered) != 0 && GetLayeredWindowAttributes(h, out _, out byte alpha, out uint flags) && (flags & LwaAlpha) != 0 && alpha == 0) continue;
            if (DwmGetWindowAttribute(h, DwmExtendedFrameBounds, out Rect r, 16) != 0 && !GetWindowRect(h, out r)) continue;
            if (r.Right <= r.Left || r.Bottom <= r.Top) continue;
            int length = GetClassNameW(h, name, name.Length);
            var kind = new ReadOnlySpan<char>(name, 0, Math.Max(length, 0));
            if (kind.SequenceEqual("Progman") || kind.SequenceEqual("WorkerW")) continue;
            IntPtr owner = GetAncestor(h, GaRootOwner);
            windows.Add(new DeskWindow(h.ToInt64(), (owner == IntPtr.Zero ? h : owner).ToInt64(), r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
                (ex & ExTopmost) != 0));
        }
        return windows;
    }

    /// <summary>A window's class, for the report a person reads (--window-depth); empty when it is gone.</summary>
    public static string Kind(long id)
    {
        var name = new char[128];
        int length = GetClassNameW(new IntPtr(id), name, name.Length);
        return length > 0 ? new string(name, 0, length) : "";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? kind, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint which);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, [Out] char[] name, int max);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int which, out Rect value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int which, out int value, int size);
}

/// <summary>
/// Keeps the list of the desktop's windows fresh on a thread of its own, about sixty times a second, while Depth
/// between windows is drawn. <see cref="Now"/> is the same list until a window moves, opens, closes or changes
/// place in the order, so whoever reads it can tell a change by the list itself.
/// </summary>
public sealed class DeskWindowWatch : IDisposable
{
    private volatile IReadOnlyList<DeskWindow> now;
    private volatile bool stop;

    public IReadOnlyList<DeskWindow> Now => now;

    public DeskWindowWatch()
    {
        now = DeskWindows.List();
        new Thread(Run) { IsBackground = true, Name = "desk windows" }.Start();
    }

    private void Run()
    {
        while (!stop)
        {
            Thread.Sleep(15);
            List<DeskWindow> list = DeskWindows.List();
            IReadOnlyList<DeskWindow> was = now;
            bool same = list.Count == was.Count;
            for (int i = 0; same && i < list.Count; i++) same = list[i] == was[i];
            if (!same) now = list;
        }
    }

    /// <summary>The thread ends by itself after its next look.</summary>
    public void Dispose() => stop = true;
}
