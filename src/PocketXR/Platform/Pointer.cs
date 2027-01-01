using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>The mouse pointer: where it is, putting it somewhere, and keeping it off the glasses' own display.</summary>
public static class Pointer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    /// <summary>Where the pointer is on the desktop, in pixels; null when Windows will not say (a locked screen).</summary>
    public static (int X, int Y)? Position => GetCursorPos(out NativePoint p) ? (p.X, p.Y) : null;

    public static void MoveTo(int x, int y) => SetCursorPos(x, y);

    /// <summary>Puts the pointer at [u], [v] (0 to 1 from the left and from the top) of a display.</summary>
    public static void MoveTo(DisplayInfo d, double u, double v) =>
        SetCursorPos(d.X + (int)Math.Round((d.Width - 1) * Math.Clamp(u, 0, 1)), d.Y + (int)Math.Round((d.Height - 1) * Math.Clamp(v, 0, 1)));

    /// <summary>The box the pointer is held in now, by Fence.</summary>
    private static StrayWindows.Box? fenced;

    /// <summary>
    /// Holds the pointer inside [box], or lets it go with null. Windows drops the hold whenever another window comes to
    /// the front, so this is called again and again. A program that holds the pointer itself (a game) is left alone.
    /// </summary>
    public static void Fence(StrayWindows.Box? box)
    {
        if (box == null && fenced == null) return;
        if (!GetClipCursor(out NativeRect now)) return;
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77);
        bool free = now.Left <= x && now.Top <= y && now.Right >= x + GetSystemMetrics(78) && now.Bottom >= y + GetSystemMetrics(79);
        bool ours = fenced is StrayWindows.Box f && Same(now, f);
        if (box is StrayWindows.Box b)
        {
            if (Same(now, b) || !(free || ours)) return;
            var r = new NativeRect { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
            bool held = ClipCursor(ref r);
            if (fenced != b) Log.P(held ? $"pointer: kept to {b.Left},{b.Top} to {b.Right},{b.Bottom}, off the glasses' own display" : "pointer: Windows would not keep it off the glasses' own display");
            fenced = b;
        }
        else
        {
            if (ours) ClipCursor(IntPtr.Zero);
            fenced = null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private static bool Same(NativeRect r, StrayWindows.Box b) => r.Left == b.Left && r.Top == b.Top && r.Right == b.Right && r.Bottom == b.Bottom;

    /// <summary>Presses or lets go of the left mouse button where the pointer is (hand tracking's pinch). Windows
    /// does not let it reach a window run as administrator.</summary>
    public static void Button(bool down)
    {
        var input = new MouseInput { Type = 0, Flags = down ? 0x0002u : 0x0004u };
        SendInput(1, new[] { input }, Marshal.SizeOf<MouseInput>());
    }

    /// <summary>Moves the pointer as a mouse does, from where it is (Windows' own speed setting applies).</summary>
    public static void Nudge(int dx, int dy) =>
        SendInput(1, new[] { new MouseInput { Type = 0, Flags = 0x0001u, Dx = dx, Dy = dy } }, Marshal.SizeOf<MouseInput>());

    /// <summary>Turns the mouse wheel where the pointer is, 120 a notch: [up] towards the top, [right] sideways.</summary>
    public static void Wheel(int up, int right)
    {
        var turns = new List<MouseInput>();
        if (up != 0) turns.Add(new MouseInput { Type = 0, Flags = 0x0800u, MouseData = unchecked((uint)up) });
        if (right != 0) turns.Add(new MouseInput { Type = 0, Flags = 0x1000u, MouseData = unchecked((uint)right) });
        if (turns.Count > 0) SendInput((uint)turns.Count, turns.ToArray(), Marshal.SizeOf<MouseInput>());
    }

    // INPUT with its MOUSEINPUT, laid out as on 64-bit Windows (40 bytes: the union starts 8 bytes in).
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct MouseInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public int Dx;
        [FieldOffset(12)] public int Dy;
        [FieldOffset(16)] public uint MouseData;
        [FieldOffset(20)] public uint Flags;
        [FieldOffset(24)] public uint Time;
        [FieldOffset(32)] public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, MouseInput[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(ref NativeRect r);
    [DllImport("user32.dll")]
    private static extern bool ClipCursor(IntPtr none);
    [DllImport("user32.dll")]
    private static extern bool GetClipCursor(out NativeRect r);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int which);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint p);
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
}

/// <summary>"Open when I sign in to Windows": a value under the person's own Run key. No administrator rights.</summary>
public static class SignIn
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Pocket XR";

    public static void Set(bool on)
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            if (run == null) return;
            string? exe = Environment.ProcessPath;
            if (on && exe != null) run.SetValue(Name, $"\"{exe}\"");
            else run.DeleteValue(Name, throwOnMissingValue: false);
            Log.P($"open at sign-in: {(on ? "on" : "off")}");
        }
        catch (Exception e)
        {
            Log.P($"open at sign-in: Windows refused: {e.Message}");
        }
    }
}
