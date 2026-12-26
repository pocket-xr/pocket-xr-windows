using System;
using System.Collections.Generic;

namespace PocketXR.Core;

/// <summary>The two ways the write-ups build a first generation command (VitureGen1Protocol.Variant on the Mac).</summary>
public enum VitureGen1Variant
{
    Webxr,
    C,
}

public static class VitureGen1VariantExt
{
    public static string Label(this VitureGen1Variant v) => v == VitureGen1Variant.Webxr
        ? "CRC from 0xFFFF, big endian, end marker 0x03" : "CRC from 0, little endian, no end marker";

    internal static int CrcStart(this VitureGen1Variant v) => v == VitureGen1Variant.Webxr ? 0xFFFF : 0;
    internal static bool CrcBigEndian(this VitureGen1Variant v) => v == VitureGen1Variant.Webxr;
    internal static bool HasEndMarker(this VitureGen1Variant v) => v == VitureGen1Variant.Webxr;

    public static VitureGen1Variant Other(this VitureGen1Variant v) =>
        v == VitureGen1Variant.Webxr ? VitureGen1Variant.C : VitureGen1Variant.Webxr;
}

/// <summary>
/// First generation VITURE glasses: the Pro XR, Pro, Luma, Luma Pro and Luma XR. Ported from Pocket XR for Mac's
/// VitureGen1Protocol, itself from Android's (1.6.7). VitureImuProtocol is the later protocol the Beast answers; these
/// glasses do not answer it: a tester's Pro XR (35CA:101D) sent nothing to Pocket XR for Windows 0.4.29, while the
/// same glasses track with this protocol on the tester's Mac (December 2026).
///
/// Android's reader was written from two public write-ups, both made by watching the glasses: bfvogel/viture-webxr-
/// extension's VITURE_PROTOCOL.md (a VITURE Pro, 35CA:101D) and mgschwan/viture_virtual_display's viture_connection.c
/// (MIT, a VITURE Pro XR). No code from either is used, and no VITURE SDK code or library. Untested on a PC: the
/// project has no first generation VITURE glasses.
///
/// Two HID interfaces, both 64 byte reports: interface 1 (the MCU) takes commands, interface 0 sends the motion.
///
/// A packet:
///
///    0  header: FF FE a command, FF FD an answer, FF FC motion
///    2  CRC-16 (polynomial 0x1021) over the length field and the [length] bytes after it
///    4  length, u16 little endian: everything from offset 6 on (8 zero bytes, the command id, 2 bytes, the data)
///    6  timestamp, u32 (motion)
///   14  command id, u16 little endian
///   16  message counter, u16 little endian
///   18  data
///
/// The write-ups differ on a command's details: VITURE_PROTOCOL.md starts the CRC at 0xFFFF, stores it big endian and
/// ends the packet with 0x03 (counted in the length); viture_connection.c starts it at 0, stores it little endian and
/// has no end marker. VitureGen1Variant has both, and the reader tries one, then the other. The tester's Pro XR
/// answered the first on the Mac.
///
/// Command 0x15 with one data byte, 1, starts the motion stream (0 stops it). Nothing else is ever sent.
///
/// Motion (FF FC): three angles in degrees from offset 18, each a float stored big endian: roll, pitch and heading,
/// made into a head pose in x right, y up, z back, Pocket XR's head axes ([Orientation]).
/// </summary>
public static class VitureGen1Protocol
{
    /// <summary>
    /// First generation VITURE glasses, as Android lists them: the Pro (0x1019, 0x101D), the Luma (0x1131) and the
    /// Luma Pro (0x1121, 0x1141). The Pro XR and Luma XR show one of these ids (the Luma XR on Android: 0x1131).
    /// </summary>
    public static readonly IReadOnlySet<int> Products = new HashSet<int> { 0x1019, 0x101D, 0x1131, 0x1121, 0x1141 };

    public static bool IsGen1(int? product) => product is int p && Products.Contains(p);

    public const int PacketBytes = 64;
    public const int McuInterface = 1;
    public const int ImuInterface = 0;

    public const int HeaderCommand = 0xFFFE;
    public const int HeaderAnswer = 0xFFFD;
    public const int HeaderImu = 0xFFFC;

    public const int CmdImu = 0x15;
    public const int DataAt = 18;
    public const byte EndMarker = 0x03;

    private static readonly int[] Table = MakeTable();

    private static int[] MakeTable()
    {
        var t = new int[256];
        for (int i = 0; i < 256; i++)
        {
            int c = i << 8;
            for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? (c << 1) ^ 0x1021 : c << 1;
            t[i] = c & 0xFFFF;
        }
        return t;
    }

    /// <summary>CRC-16, polynomial 0x1021, not reflected, from [start], over [count] bytes of [p] from [from].</summary>
    public static int Crc16(byte[] p, int from, int count, int start)
    {
        int crc = start;
        for (int i = from; i < from + count; i++) crc = ((crc << 8) ^ Table[((crc >> 8) ^ p[i]) & 0xFF]) & 0xFFFF;
        return crc;
    }

    /// <summary>A 64 byte command packet. Kept internal: the app only ever sends [ImuOn] and [ImuOff].</summary>
    internal static byte[] Command(int cmdId, byte[] data, int counter, VitureGen1Variant variant)
    {
        int length = 12 + data.Length + (variant.HasEndMarker() ? 1 : 0);
        if (6 + length > PacketBytes) throw new ArgumentException($"data too long: {data.Length}");
        var p = new byte[PacketBytes];
        p[0] = 0xFF;
        p[1] = 0xFE;
        Put16le(p, 4, length);
        Put16le(p, 14, cmdId);
        Put16le(p, 16, counter & 0xFFFF);
        data.CopyTo(p, DataAt);
        if (variant.HasEndMarker()) p[DataAt + data.Length] = EndMarker;
        int crc = Crc16(p, from: 4, count: length + 2, start: variant.CrcStart());
        if (variant.CrcBigEndian())
        {
            p[2] = (byte)(crc >> 8);
            p[3] = (byte)crc;
        }
        else
        {
            Put16le(p, 2, crc);
        }
        return p;
    }

    public static byte[] ImuOn(int counter, VitureGen1Variant variant) => Command(CmdImu, new byte[] { 1 }, counter, variant);

    public static byte[] ImuOff(int counter, VitureGen1Variant variant) => Command(CmdImu, new byte[] { 0 }, counter, variant);

    /// <summary>The packet's first two bytes, big endian; -1 when it is shorter.</summary>
    public static int Header(byte[] p) => p.Length < 2 ? -1 : p[0] << 8 | p[1];

    /// <summary>The three angles (degrees, as sent) in a motion packet, or null when it is not one or holds no number.</summary>
    public static Vec3? Angles(byte[] p)
    {
        if (p.Length < DataAt + 12 || Header(p) != HeaderImu) return null;
        var v = new Vec3(F32be(p, DataAt), F32be(p, DataAt + 4), F32be(p, DataAt + 8));
        return double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z) ? v : null;
    }

    /// <summary>
    /// The head pose for angles [a] (a0, a1, a2 in degrees), in Pocket XR's head axes.
    ///
    /// As Android 1.6.59 (pocket-xr/pocket-xr#240): the angles are roll (a0, about the glasses' front), pitch (a1,
    /// about their left) and heading (a2, about up). The pose is built heading first, then pitch, then roll about the
    /// head's own front: Ry(a2) * Rx(-a1) * Rz(-a0). Built roll first about a fixed axis, it agreed only while the head
    /// faced the heading the glasses call zero.
    /// </summary>
    public static Quat Orientation(Vec3 a)
    {
        const double Rad = Math.PI / 180;
        return (Quat.AboutY(a.Z * Rad) * Quat.AboutX(-a.Y * Rad) * Quat.AboutZ(-a.X * Rad)).Normalized;
    }

    /// <summary>The angle, radians, between two poses.</summary>
    internal static double AngleBetween(Quat a, Quat b) =>
        2 * Math.Acos(Math.Min(1, Math.Abs(a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z)));

    /// <summary>Builds a motion packet, for the checks and a fake source.</summary>
    public static byte[] EncodeImu(float a0, float a1, float a2)
    {
        var p = new byte[PacketBytes];
        p[0] = 0xFF;
        p[1] = 0xFC;
        float[] angles = { a0, a1, a2 };
        for (int k = 0; k < 3; k++)
        {
            uint bits = BitConverter.SingleToUInt32Bits(angles[k]);
            for (int i = 0; i < 4; i++) p[DataAt + 4 * k + i] = unchecked((byte)(bits >> (8 * (3 - i))));
        }
        return p;
    }

    private static double F32be(byte[] p, int i) => BitConverter.UInt32BitsToSingle(ImuFramer.U32be(p, i));

    private static void Put16le(byte[] p, int at, int v)
    {
        p[at] = (byte)v;
        p[at + 1] = (byte)(v >> 8);
    }
}

/// <summary>
/// First generation VITURE motion ([VitureGen1Protocol]) into ImuSamples, as Android's VitureGen1Framer. These glasses
/// send a finished head pose, not the gyro and the accelerometer HeadFusion takes, so each pose is turned back into
/// what a sensor in the head would have read: the turn since the last pose over the time between them (the gyro, rad/s,
/// head axes) and gravity's reaction in head axes (the accelerometer, m/s²). The samples are in head axes (x right,
/// y up, z back), which is HeadFusion's Axes.Aura, the axes Glasses.Axes gives VITURE glasses other than the Beast.
/// (A Swift struct; a class here, as VitureClock.)
/// </summary>
public sealed class VitureGen1Framer
{
    private readonly VitureClock clock;
    private uint counter;
    private Quat? last;
    private ulong lastNs;
    /// <summary>Motion packets taken.</summary>
    public int Imu { get; private set; }
    /// <summary>Answers and commands seen (not motion).</summary>
    public int Other { get; private set; }
    /// <summary>Packets that were neither, or motion holding no number.</summary>
    public int Bad { get; private set; }

    public VitureGen1Framer(double nominalHz = 60) => clock = new VitureClock(nominalHz);

    public string ClockLine => clock.Line;

    /// <summary>The sample in [packet], come at the PC's [hostNs]; null when it held no motion.</summary>
    public ImuSample? Sample(byte[] packet, ulong hostNs)
    {
        int h = VitureGen1Protocol.Header(packet);
        if (h is VitureGen1Protocol.HeaderAnswer or VitureGen1Protocol.HeaderCommand)
        {
            Other++;
            return null;
        }
        if (VitureGen1Protocol.Angles(packet) is not Vec3 a)
        {
            Bad++;
            return null;
        }
        Quat q = VitureGen1Protocol.Orientation(a);
        ulong ns = clock.ToNs(counter, hostNs);
        counter = unchecked(counter + 1);
        Vec3 gyro = last is Quat prev && ns > lastNs ? TurnRate(prev, q, (ns - lastNs) / 1e9) : new Vec3(0, 0, 0);
        last = q;
        lastNs = ns;
        Vec3 accel = q.Conjugate.Rotate(new Vec3(0, AirImuProtocol.G, 0));
        Imu++;
        return new ImuSample(timestampNs: ns, gyro: gyro, accel: accel);
    }

    /// <summary>The head-axes turn rate (rad/s) taking pose [from] to [to] in [dt] seconds.</summary>
    public static Vec3 TurnRate(Quat from, Quat to, double dt)
    {
        Quat d = from.Conjugate * to;
        if (d.W < 0) d = new Quat(-d.W, -d.X, -d.Y, -d.Z);
        double s = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        if (s < 1e-12 || dt <= 0) return new Vec3(0, 0, 0);
        double k = 2 * Math.Atan2(s, d.W) / (s * dt);
        return new Vec3(d.X * k, d.Y * k, d.Z * k);
    }
}
