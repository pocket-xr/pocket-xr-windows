using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using PocketXR.Core;

namespace PocketXR.Platform;

/// <summary>
/// The PC's own screens (built in or a monitor) switched off and on again through Windows' display configuration (SetDisplayConfig), for
/// "Use only the glasses" (Core.PcScreenOff decides when).
///
/// Off: Windows' active paths without the PC's screens', applied but not saved in Windows' own memory of display
/// setups, so whatever happens to Pocket XR, Windows' remembered setup is unchanged: unplugging the glasses, or the
/// floating screens going when Pocket XR stops or crashes (the driver's watchdog), makes Windows apply that again.
///
/// Before it is turned off, the paths and modes as they were are written to a file (Core.PcScreenOff.Record), so they
/// are put back exactly; and if Pocket XR stopped without putting them back, the next start does.
/// </summary>
public static class PcScreen
{
    private const uint QdcOnlyActivePaths = 2;
    private const uint SdcApply = 0x80, SdcUseSuppliedDisplayConfig = 0x20, SdcAllowChanges = 0x400, SdcTopologyExtend = 0x04,
        SdcUseDatabaseCurrent = 0x0F;
    private const int PathSize = PcScreenOff.PathSize, ModeSize = PcScreenOff.ModeSize;

    /// <summary>The record kept while the PC's screen is off.</summary>
    public static string RecordFile => Path.Combine(Log.Shared.Folder, "pc-screen-off.txt");

    /// <summary>Pocket XR has the PC's screens off now (MoveDisplays then saves nothing in Windows' memory).</summary>
    public static bool HeldOff { get; private set; }

    /// <summary>Whether a screen of the PC's own is on now (one of Windows' active paths goes to it).</summary>
    public static bool AnyActive() => Query() is var (paths, count, _, _) && PcScreenPaths(paths, count).Count > 0;

    /// <summary>Whether every screen in [record] is on now.</summary>
    private static bool AllActive(PcScreenOff.Record record)
    {
        if (Query() is not var (paths, count, _, _)) return false;
        var on = new HashSet<(long, uint)>();
        for (int i = 0; i < count; i++) on.Add(Target(paths, i));
        foreach ((long Adapter, uint Target) panel in record.Panels) if (!on.Contains(panel)) return false;
        return true;
    }

    /// <summary>
    /// Turns the PC's screens off, the display Windows calls [mainGdi] made main. True when Windows took it, with how
    /// many went off in [count]. Refused (and nothing changed) when no other display is on.
    /// </summary>
    public static bool TurnOff(string? mainGdi, out int count, out string why)
    {
        count = 0;
        if (Query() is not var (paths, pathCount, modes, modeCount))
        {
            why = "the display configuration could not be read";
            return false;
        }
        List<int> panels = PcScreenPaths(paths, pathCount);
        if (panels.Count == 0)
        {
            why = "no screen of this PC's own is on";
            return false;
        }
        // A screen of the PC's showing a copy of another display (Windows' Duplicate): its path and the other's share one
        // source, so turning it off took a floating screen with it (dann1551, 9 Dec 2026), and Pocket XR made that
        // again, over and over. Not turned off until Windows extends the desktop again.
        foreach (int panel in panels)
        {
            string panelSource = SourceName(paths, panel);
            for (int i = 0; i < pathCount; i++)
            {
                if (panels.Contains(i) || panelSource.Length == 0) continue;
                if (string.Equals(SourceName(paths, i), panelSource, StringComparison.OrdinalIgnoreCase))
                {
                    why = $"this PC's screen is a copy of another display ({panelSource}, Windows is duplicating)";
                    return false;
                }
            }
        }
        int main = -1;
        for (int i = 0; i < pathCount && mainGdi != null; i++)
            if (string.Equals(SourceName(paths, i), mainGdi, StringComparison.OrdinalIgnoreCase)) main = i;
        if (PcScreenOff.Without(paths, pathCount, modes, modeCount, panels, main) is not var (p, pc, m, mc))
        {
            why = "no other display is on";
            return false;
        }
        var record = new PcScreenOff.Record(Copy(paths, pathCount * PathSize), pathCount, Copy(modes, modeCount * ModeSize), modeCount, panels.ConvertAll(i => Target(paths, i)),
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
            File.WriteAllText(RecordFile, PcScreenOff.Format(record));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without the record a crash could not be undone at the next start: not turned off.
            why = $"its record could not be written: {e.Message}";
            return false;
        }
        HeldOff = true;
        int r = SetDisplayConfig(pc, p, mc, m, SdcApply | SdcUseSuppliedDisplayConfig | SdcAllowChanges);
        if (r != 0)
        {
            HeldOff = false;
            Forget();
            why = $"Windows refused: error {r}";
            return false;
        }
        count = panels.Count;
        why = "";
        return true;
    }

    /// <summary>
    /// Puts the displays back as the record has them. Tried in turn, stopping at the first that leaves the PC's
    /// screens on: the record exactly; Windows' own remembered setup for the displays there now; Windows' Extend (every
    /// display on). [after]: says what was done, for the log. The record is then forgotten.
    /// </summary>
    public static bool Restore(out string after)
    {
        HeldOff = false;
        PcScreenOff.Record? record = Read();
        Forget();
        if (record != null ? AllActive(record) : AnyActive())
        {
            after = "on already";
            return true;
        }
        if (record != null && SetDisplayConfig(record.PathCount, record.Paths, record.ModeCount, record.Modes,
                SdcApply | SdcUseSuppliedDisplayConfig | SdcAllowChanges) == 0 && AllActive(record))
        {
            after = "put back exactly as it was";
            return true;
        }
        if (SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcApply | SdcUseDatabaseCurrent) == 0 && AnyActive())
        {
            after = "put back as Windows remembers it for these displays";
            return true;
        }
        int r = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcApply | SdcTopologyExtend);
        bool on = AnyActive();
        after = on ? "the desktop extended across every display (Windows' Extend)" : $"not put back (Extend: {(r == 0 ? "done, but no screen of this PC is on" : $"error {r}")})";
        return on;
    }

    /// <summary>
    /// At start: Pocket XR stopped last time without putting the PC's screen back (a crash, or it was ended). The
    /// record exactly, if the same displays are there; else only if no real display is on now (the floating screens
    /// went with Pocket XR, and Windows has applied its own remembered setup, which is the person's), Extend.
    /// </summary>
    public static void RecoverAtStart()
    {
        if (!File.Exists(RecordFile)) return;
        PcScreenOff.Record? record = Read();
        Forget();
        if (record != null && SetDisplayConfig(record.PathCount, record.Paths, record.ModeCount, record.Modes,
                SdcApply | SdcUseSuppliedDisplayConfig | SdcAllowChanges) == 0)
        {
            Log.P($"this PC's screen: Pocket XR stopped with it off ({record.When}); put back exactly as it was");
            return;
        }
        bool real = Displays.List().Exists(d => !Displays.IsVirtual(d));
        if (real)
        {
            Log.P($"this PC's screen: Pocket XR stopped with it off ({record?.When ?? "record damaged"}); Windows has put its own setup back already: {Displays.Describe(Displays.List())}");
            return;
        }
        int r = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcApply | SdcTopologyExtend);
        Log.P($"this PC's screen: Pocket XR stopped with it off and no real display is on; Windows' Extend: {(r == 0 ? "done" : $"error {r}")}");
    }

    /// <summary>The screen came back on by someone else's doing: the record is forgotten and nothing changed.</summary>
    public static void LetGo()
    {
        HeldOff = false;
        Forget();
    }

    /// <summary>Best effort when Pocket XR is going down without its usual stop (an unhandled error).</summary>
    public static void RestoreIfHeld()
    {
        if (!HeldOff) return;
        try { Restore(out _); } catch (Exception) { }
    }

    private static PcScreenOff.Record? Read()
    {
        try { return File.Exists(RecordFile) ? PcScreenOff.Parse(File.ReadAllText(RecordFile)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void Forget()
    {
        try { File.Delete(RecordFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.P($"this PC's screen: record not deleted: {e.Message}"); }
    }

    private static byte[] Copy(byte[] b, long length)
    {
        var c = new byte[length];
        Array.Copy(b, c, length);
        return c;
    }

    /// <summary>The active paths that go to the PC's own screens (Displays.IsPcScreenTarget).</summary>
    private static List<int> PcScreenPaths(byte[] paths, uint count)
    {
        var found = new List<int>();
        for (int i = 0; i < count; i++)
        {
            (long adapter, uint id) = Target(paths, i);
            if (Displays.IsPcScreenTarget(adapter, id, BitConverter.ToUInt32(paths, i * PathSize + 36))) found.Add(i);
        }
        return found;
    }

    private static (long Adapter, uint Id) Target(byte[] paths, int i) =>
        (BitConverter.ToInt64(paths, i * PathSize + 20), BitConverter.ToUInt32(paths, i * PathSize + 28));

    private static string SourceName(byte[] paths, int i)
    {
        var b = new byte[84];
        BitConverter.TryWriteBytes(b.AsSpan(0, 4), 1); // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
        BitConverter.TryWriteBytes(b.AsSpan(4, 4), 84);
        Array.Copy(paths, i * PathSize, b, 8, 12); // adapter and source id
        if (DisplayConfigGetDeviceInfo(b) != 0) return "";
        string s = System.Text.Encoding.Unicode.GetString(b, 20, 64);
        int end = s.IndexOf('\0');
        return end >= 0 ? s[..end] : s;
    }

    private static (byte[] Paths, uint PathCount, byte[] Modes, uint ModeCount)? Query()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out uint pathCount, out uint modeCount) != 0) return null;
            var paths = new byte[Math.Max(pathCount, 1) * PathSize];
            var modes = new byte[Math.Max(modeCount, 1) * ModeSize];
            int r = QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (r == 122) continue; // the set changed between the two calls
            if (r != 0) return null;
            return (paths, pathCount, modes, modeCount);
        }
        return null;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);
    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [In, Out] byte[] paths, ref uint modeCount, [In, Out] byte[] modes, IntPtr topology);
    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, [In] byte[] paths, uint modeCount, [In] byte[] modes, uint flags);
    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, IntPtr paths, uint modeCount, IntPtr modes, uint flags);
    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);
}
