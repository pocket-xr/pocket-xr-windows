using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PocketXR.Core;
using Box = PocketXR.Core.StrayWindows.Box;

namespace PocketXR.Platform;

/// <summary>
/// Moves windows off the glasses' own display, where the Space covers them, onto a screen that can be seen
/// (StrayWindows). Any program's window with a title bar or a frame counts, Pocket XR's own panels too; its picture in
/// the glasses, notes and menus have neither. The log says how many were moved, never which.
/// </summary>
internal sealed class WindowSweeper
{
    private const int GwlStyle = -16, GwlExStyle = -20;
    private const long WsCaption = 0x00C00000, WsThickFrame = 0x00040000, WsExToolWindow = 0x80, WsChild = 0x40000000;
    private const uint SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpAsync = 0x4000;
    private const int SwMaximize = 3, SwShowNoActivate = 4, WpfAsync = 4;

    private readonly StrayTries tries = new();
    private int busy;

    /// <summary>Looks once, on a thread of its own, and moves what is on [glasses] to [to]. Nothing while the last look
    /// is still going, or a mouse button is down (a window may be on its way across).</summary>
    public void Sweep(DisplayInfo glasses, DisplayInfo to)
    {
        if (GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0) return;
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        Task.Run(() =>
        {
            try { Look(Bounds(glasses), WorkArea(to), to); }
            catch (Exception e) { Log.P($"windows on the glasses' display: not moved: {e.Message}"); }
            finally { Volatile.Write(ref busy, 0); }
        });
    }

    private void Look(Box glasses, Box work, DisplayInfo to)
    {
        var there = new Dictionary<long, Box>();
        EnumWindows((hwnd, _) =>
        {
            if (IsAppWindow(hwnd) && GetWindowRect(hwnd, out NativeRect r) && StrayWindows.IsOn(r.Box, glasses)) there[hwnd.ToInt64()] = r.Box;
            return true;
        }, IntPtr.Zero);
        int moved = 0, refused = 0;
        foreach (long w in tries.ToMove(there.Keys))
        {
            if (Move(new IntPtr(w), there[w], glasses, work)) moved++;
            else refused++;
        }
        if (moved > 0) Log.P($"windows on the glasses' own display, where the Space covers them: {moved} moved to {to.GdiName}");
        if (refused > 0) Log.P($"windows on the glasses' own display: Windows did not let {refused} be moved (a program run as administrator, as a rule)");
    }

    /// <summary>A window a person would call one: shown, not minimised, its own, with a title bar or a frame, not one of
    /// the hidden ("cloaked") ones Windows keeps for Store apps and other desktops, and answering.</summary>
    private static bool IsAppWindow(IntPtr hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero) return false; // GW_OWNER
        long style = GetWindowLongPtrW(hwnd, GwlStyle).ToInt64(), ex = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
        if ((style & WsChild) != 0 || (ex & WsExToolWindow) != 0 || (style & (WsCaption | WsThickFrame)) == 0) return false;
        if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return false; // DWMWA_CLOAKED
        return !IsHungAppWindow(hwnd);
    }

    /// <summary>Asked of the window without waiting for its program to answer.</summary>
    private static bool Move(IntPtr hwnd, Box at, Box glasses, Box work)
    {
        if (IsZoomed(hwnd))
        {
            // A maximised window stays on its monitor: it is made its usual size on the other screen, then maximised there.
            var place = new Placement { Length = Marshal.SizeOf<Placement>() };
            if (!GetWindowPlacement(hwnd, ref place)) return false;
            Box to = StrayWindows.Move(place.Normal.Box, glasses, work);
            place.Normal = new NativeRect { Left = to.Left, Top = to.Top, Right = to.Right, Bottom = to.Bottom };
            place.Flags = WpfAsync;
            place.ShowCmd = SwShowNoActivate;
            return SetWindowPlacement(hwnd, ref place) && ShowWindowAsync(hwnd, SwMaximize);
        }
        Box b = StrayWindows.Move(at, glasses, work);
        return SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, SwpNoZOrder | SwpNoActivate | SwpAsync);
    }

    public static Box Bounds(DisplayInfo d) => new(d.X, d.Y, d.X + d.Width, d.Y + d.Height);

    /// <summary>The display less its taskbar.</summary>
    private static Box WorkArea(DisplayInfo d)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        IntPtr monitor = MonitorFromPoint(new NativePoint { X = d.X + d.Width / 2, Y = d.Y + d.Height / 2 }, 0);
        return monitor != IntPtr.Zero && GetMonitorInfoW(monitor, ref info) ? info.Work.Box : Bounds(d);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
        public readonly Box Box => new(Left, Top, Right, Bottom);
    }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Placement { public int Length, Flags, ShowCmd; public NativePoint Min, Max; public NativeRect Normal; }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint which);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement place);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement place);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int show);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(NativePoint p, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
