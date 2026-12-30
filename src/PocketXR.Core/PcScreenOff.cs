using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PocketXR.Core;

/// <summary>
/// "Use only the glasses (turn off this PC's screen)": while the Space is drawn, the PC's own screens are switched off:
/// the built-in one and any monitor, never the glasses or a virtual display. Up to 0.4.34 it was only the built-in one,
/// so on a laptop showing only on a monitor the switch did nothing (Pierre Zammit, 30 Dec 2026).
///
/// Windows does the same to the built-in screen by itself on some laptops when glasses are plugged in (a tester's GPD
/// Pocket 4 with XREAL One Pro glasses, 0.4.21: Windows showed only the glasses, and with Pocket XR's screens added the
/// displays kept changing). The rules here decide when; the Windows calls are in Platform.PcScreen.
///
/// Never fights Windows or the person: if the screen comes back on while Pocket XR has it off (Win+P, Windows' own
/// Settings, a driver), Pocket XR lets go and does not turn it off again until the Space has stopped and started.
/// </summary>
public sealed class PcScreenOff
{
    public enum Step
    {
        /// <summary>Nothing to do.</summary>
        None,
        /// <summary>Turn the PC's screen off now, keeping a record of how the displays were.</summary>
        TurnOff,
        /// <summary>Put the displays back as they were before it was turned off.</summary>
        Restore,
        /// <summary>The screen came back on by someone else's doing: forget the record, change nothing.</summary>
        LetGo,
    }

    /// <summary>Pocket XR has the PC's screen off now.</summary>
    public bool Held { get; private set; }

    /// <summary>The screen came back on while held: not turned off again until the Space stops.</summary>
    public bool Yielded { get; private set; }

    /// <summary>
    /// What to do now. [settingOn]: the switch in Settings. [spaceShown]: the Space is drawn on the glasses, with
    /// [floating] floating screens on Windows' desktop. [panelActive]: a screen of the PC's own is on now.
    /// </summary>
    public Step Next(bool settingOn, bool spaceShown, int floating, bool panelActive)
    {
        bool shown = spaceShown && floating > 0;
        if (Held)
        {
            // The floating screens are the only screens left: without them (or the glasses, or the switch) the PC's
            // own screen comes back first, so the person is never left with nothing to see.
            if (!settingOn || !shown) return Step.Restore;
            if (panelActive) return Step.LetGo;
            return Step.None;
        }
        if (!shown || !settingOn) Yielded = false;
        return settingOn && shown && panelActive && !Yielded ? Step.TurnOff : Step.None;
    }

    /// <summary>[step] was done (or tried: [ok] says whether Windows took it).</summary>
    public void Done(Step step, bool ok)
    {
        switch (step)
        {
            case Step.TurnOff:
                Held = ok;
                // Refused: not asked again until the Space stops, so a refusal cannot loop.
                if (!ok) Yielded = true;
                break;
            case Step.Restore:
                Held = false;
                break;
            case Step.LetGo:
                Held = false;
                Yielded = true;
                break;
        }
    }

    // MARK: the record kept while the screen is off

    private const string Head = "pocketxr-pc-screen-off 1";

    /// <summary>
    /// The record written before the screen is turned off, so the displays can be put back exactly, even after a crash
    /// (at the next start): Windows' active display paths and modes as they were, and which targets were the PC's screens.
    /// </summary>
    public sealed record Record(byte[] Paths, uint PathCount, byte[] Modes, uint ModeCount, IReadOnlyList<(long Adapter, uint Target)> Panels, string When);

    public static string Format(Record r)
    {
        var sb = new StringBuilder();
        sb.Append(Head).Append('\n');
        sb.Append("when ").Append(r.When).Append('\n');
        foreach ((long adapter, uint target) in r.Panels)
            sb.Append("panel ").Append(adapter.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(target.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("paths ").Append(r.PathCount.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Convert.ToHexString(r.Paths)).Append('\n');
        sb.Append("modes ").Append(r.ModeCount.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Convert.ToHexString(r.Modes)).Append('\n');
        return sb.ToString();
    }

    /// <summary>The record in [text], or null when it is not one (or is damaged).</summary>
    public static Record? Parse(string text)
    {
        string[] lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0] != Head) return null;
        string when = "";
        var panels = new List<(long Adapter, uint Target)>();
        uint? pathCount = null, modeCount = null;
        byte[]? paths = null, modes = null;
        try
        {
            foreach (string line in lines[1..])
            {
                string[] p = line.Split(' ');
                switch (p[0])
                {
                    case "when":
                        when = line.Length > 5 ? line[5..] : "";
                        break;
                    case "panel" when p.Length == 3:
                        panels.Add((long.Parse(p[1], CultureInfo.InvariantCulture), uint.Parse(p[2], CultureInfo.InvariantCulture)));
                        break;
                    case "paths" when p.Length == 3:
                        pathCount = uint.Parse(p[1], CultureInfo.InvariantCulture);
                        paths = Convert.FromHexString(p[2]);
                        break;
                    case "modes" when p.Length == 3:
                        modeCount = uint.Parse(p[1], CultureInfo.InvariantCulture);
                        modes = Convert.FromHexString(p[2]);
                        break;
                }
            }
        }
        catch (FormatException) { return null; }
        catch (OverflowException) { return null; }
        if (panels.Count == 0 || paths == null || modes == null || pathCount is not uint pc || modeCount is not uint mc) return null;
        if (pc == 0 || paths.Length != pc * PathSize || modes.Length != mc * ModeSize) return null;
        return new Record(paths, pc, modes, mc, panels, when);
    }

    // MARK: the display paths without the PC's screen

    /// <summary>Sizes of Windows' DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO, in bytes.</summary>
    public const int PathSize = 72, ModeSize = 64;
    private const uint InvalidMode = 0xFFFFFFFF;

    /// <summary>
    /// DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY values that mean a screen built into the PC: internal, LVDS, embedded
    /// DisplayPort, embedded UDI.
    /// </summary>
    public static bool IsBuiltIn(uint outputTechnology) => outputTechnology is 0x80000000 or 6 or 11 or 13;

    /// <summary>
    /// Whether an active display is one of the PC's own screens, to be turned off: a built-in one always; any other
    /// unless it is the glasses, or a display made by a driver ([isVirtual], or Windows calls it an indirect virtual
    /// one), or it gave no name to tell by ([known]: Windows answered who it is).
    /// </summary>
    public static bool IsPcScreen(uint outputTechnology, bool known, bool isGlasses, bool isVirtual) =>
        !isGlasses && !isVirtual && (IsBuiltIn(outputTechnology) || (known && outputTechnology != 17));

    /// <summary>
    /// Windows' active paths and modes ([paths], [modes] as QueryDisplayConfig gives them) without the paths [drop], the modes
    /// no other path uses taken out and the others' indices renumbered. Each source left keeps its place, all moved
    /// together so the source at [mainAt] (a path index, before the drop) is at 0,0, since Windows refuses a set with
    /// no display there. Null when [drop] is every path: nothing would be left on.
    /// </summary>
    public static (byte[] Paths, uint PathCount, byte[] Modes, uint ModeCount)? Without(byte[] paths, uint pathCount, byte[] modes, uint modeCount, IReadOnlyCollection<int> drop, int mainAt)
    {
        var dropped = new HashSet<int>(drop);
        if (dropped.Count == 0 || dropped.Count >= pathCount) return null;
        foreach (int d in dropped) if (d < 0 || d >= pathCount) return null;
        var keepPaths = new List<int>();
        for (int i = 0; i < pathCount; i++) if (!dropped.Contains(i)) keepPaths.Add(i);
        // Modes used by the paths kept, in their old order.
        var used = new SortedSet<uint>();
        foreach (int i in keepPaths)
        {
            uint s = BitConverter.ToUInt32(paths, i * PathSize + 12), t = BitConverter.ToUInt32(paths, i * PathSize + 32);
            if (s != InvalidMode && s < modeCount) used.Add(s);
            if (t != InvalidMode && t < modeCount) used.Add(t);
        }
        var newIndex = new Dictionary<uint, uint>();
        var outModes = new byte[Math.Max(used.Count, 1) * ModeSize];
        uint n = 0;
        foreach (uint m in used)
        {
            Array.Copy(modes, (int)m * ModeSize, outModes, (int)n * ModeSize, ModeSize);
            newIndex[m] = n++;
        }
        var outPaths = new byte[keepPaths.Count * PathSize];
        for (int k = 0; k < keepPaths.Count; k++)
        {
            Array.Copy(paths, keepPaths[k] * PathSize, outPaths, k * PathSize, PathSize);
            foreach (int field in new[] { 12, 32 })
            {
                uint old = BitConverter.ToUInt32(outPaths, k * PathSize + field);
                uint now = old != InvalidMode && newIndex.TryGetValue(old, out uint ni) ? ni : InvalidMode;
                BitConverter.TryWriteBytes(outPaths.AsSpan(k * PathSize + field, 4), now);
            }
        }
        // Source modes (type 1): their places, moved so the main one is at 0,0.
        int mainKept = keepPaths.IndexOf(mainAt);
        uint mainMode = mainKept >= 0 ? BitConverter.ToUInt32(outPaths, mainKept * PathSize + 12) : InvalidMode;
        if (mainMode == InvalidMode || mainMode >= n || BitConverter.ToUInt32(outModes, (int)mainMode * ModeSize) != 1)
        {
            // No main given (or it has no source mode): the first source mode left is made main.
            mainMode = InvalidMode;
            for (uint m = 0; m < n && mainMode == InvalidMode; m++)
                if (BitConverter.ToUInt32(outModes, (int)m * ModeSize) == 1) mainMode = m;
        }
        if (mainMode != InvalidMode)
        {
            int dx = -BitConverter.ToInt32(outModes, (int)mainMode * ModeSize + 28), dy = -BitConverter.ToInt32(outModes, (int)mainMode * ModeSize + 32);
            for (uint m = 0; m < n; m++)
            {
                int at = (int)m * ModeSize;
                if (BitConverter.ToUInt32(outModes, at) != 1) continue;
                BitConverter.TryWriteBytes(outModes.AsSpan(at + 28, 4), BitConverter.ToInt32(outModes, at + 28) + dx);
                BitConverter.TryWriteBytes(outModes.AsSpan(at + 32, 4), BitConverter.ToInt32(outModes, at + 32) + dy);
            }
        }
        return (outPaths, (uint)keepPaths.Count, outModes, n);
    }
}

/// <summary>
/// Stops Pocket XR and Windows answering each other's display changes for ever. Each change Pocket XR asks of Windows
/// (extend the desktop, a main display, the floating screens' places, the PC's screen off) makes Windows say the
/// displays changed, and Pocket XR looks again; if what it finds makes it ask again, round and round, the screens
/// "cycle endlessly" (a tester's GPD Pocket 4, 0.4.21). More than [Limit] asks in [WindowS] seconds, and Pocket XR
/// stops asking for [PauseS] seconds, saying so once in the log. Putting the PC's screen back is never held back.
/// </summary>
public sealed class DisplayChangeGuard
{
    public const int Limit = 8;
    public const double WindowS = 20, PauseS = 60;

    private readonly List<double> asks = new();
    private double pausedUntil = double.NegativeInfinity;

    /// <summary>Asks were stopped at the last call to May (for the log, once per pause).</summary>
    public bool JustPaused { get; private set; }

    /// <summary>Whether Pocket XR may ask Windows for a change now; counts it if so.</summary>
    public bool May(double now)
    {
        JustPaused = false;
        if (now < pausedUntil) return false;
        asks.RemoveAll(t => now - t > WindowS);
        if (asks.Count >= Limit)
        {
            asks.Clear();
            pausedUntil = now + PauseS;
            JustPaused = true;
            return false;
        }
        asks.Add(now);
        return true;
    }

    public bool Paused(double now) => now < pausedUntil;
}
