using System;
using System.Linq;
using System.Text;
using PocketXR.Core;

namespace PocketXR.Checks;

// First generation VITURE glasses (VitureGen1Protocol, VitureGen1Framer): the Mac's VitureGen1Checks, with the Pro XR
// and Luma Ultra a tester plugged into a PC on 25 Dec 2026, and the 1920 x 1200 mode (GlassesPanelMode).
public static class VitureGen1Checks
{
    private const double Rad = Math.PI / 180;
    private static bool Near(double a, double b, double tolerance) => Check.Near(a, b, tolerance);

    public static void Run()
    {
        Protocol();
        Motion();
        Models();
        PanelMode();
        Poses();
    }

    /// <summary>A glasses bridge's poses (PoseProtocol), into the view.</summary>
    private static void Poses()
    {
        static byte[] Packet(double yaw, double pitch, double roll)
        {
            var b = new byte[52];
            new[] { 0, 0, 0, yaw, pitch, roll }.SelectMany(BitConverter.GetBytes).ToArray().CopyTo(b, 0);
            return b;
        }
        static Vec3 Ahead(byte[] p) => PoseProtocol.Read(p)!.Value.Rotate(new Vec3(0, 0, -1));
        Check.That(PoseProtocol.Read(Packet(0, 0, 0)) is Quat level && VitureGen1Protocol.AngleBetween(level, Quat.Identity) < 1e-9, "a level pose is no turn");
        Vec3 left = Ahead(Packet(90, 0, 0)), down = Ahead(Packet(0, 30, 0));
        Check.That(Near(left.X, -1, 1e-9) && Near(left.Z, 0, 1e-9), "yaw 90 looks left");
        Check.That(Near(down.Y, -0.5, 1e-9) && Near(down.X, 0, 1e-9), "pitch 30 looks down 30 degrees");
        Check.That(PoseProtocol.Read(Packet(0, 0, 30)) is Quat roll && VitureGen1Protocol.AngleBetween(roll, Quat.AboutZ(-30 * Rad)) < 1e-9, "roll is about the head's front");
        Check.That(PoseProtocol.Read(Packet(0, 0, 0).AsSpan(0, 47)) == null && PoseProtocol.Read(Packet(double.NaN, 0, 0)) == null, "short or broken packets are refused");

        var f = new HeadFusion(Ultra.Axes);
        for (int i = 0; i <= 30; i++) f.ReportPose(PoseProtocol.Orientation(100 + i, 0, 0), arrived: i * 0.01);
        Check.That(Near(f.View().Yaw / Rad, 30, 1e-6), "the first pose is straight ahead, and a turn from it turns the view");
        Check.That(Near(f.LastGyro.Y, 100 * Rad, 1e-6) && f.Latest() is HeadSample s && Near(s.HostTime, 0.3, 1e-9), "with its rate, for the prediction");
        f.ReportPose(PoseProtocol.Orientation(130, 0, 0), arrived: 0.3);
        Check.That(Near(f.LastGyro.Y, 100 * Rad, 1e-6), "two poses at one time do not make a rate");
        f.Recentre();
        f.ReportPose(PoseProtocol.Orientation(130, 0, 0), arrived: 0.31);
        Check.That(Near(f.View().Yaw, 0, 1e-9), "and a recentre works");
    }

    private static void Protocol()
    {
        byte[] digits = Encoding.ASCII.GetBytes("123456789");
        Check.That(VitureGen1Protocol.Crc16(digits, from: 0, count: 9, start: 0xFFFF) == 0x29B1, "the CRC from 0xFFFF is CCITT-FALSE's");
        Check.That(VitureGen1Protocol.Crc16(digits, from: 0, count: 9, start: 0) == 0x31C3, "the CRC from 0 is XMODEM's");

        byte[] w = VitureGen1Protocol.ImuOn(counter: 0, VitureGen1Variant.Webxr);
        Check.That(w.Length == 64 && w[0] == 0xFF && w[1] == 0xFE, "a command is 64 bytes and starts FF FE");
        Check.That(w[4] == 14 && w[5] == 0, "its length: 8 + 2 + 2 + 1 data + 1 end marker");
        Check.That(w[14] == 0x15 && w[15] == 0 && w[18] == 1 && w[19] == 3, "command 0x15, data 1, then the end marker");
        int wc = VitureGen1Protocol.Crc16(w, from: 4, count: 16, start: 0xFFFF);
        Check.That(w[2] == wc >> 8 && w[3] == (wc & 0xFF), "its CRC from 0xFFFF, big endian");
        byte[] c = VitureGen1Protocol.ImuOn(counter: 0, VitureGen1Variant.C);
        Check.That(c[4] == 13 && c[18] == 1 && c[19] == 0, "the other way: no end marker");
        int cc = VitureGen1Protocol.Crc16(c, from: 4, count: 15, start: 0);
        Check.That(c[2] == (cc & 0xFF) && c[3] == cc >> 8, "its CRC from 0, little endian");
        Check.That(VitureGen1Variant.Webxr.Other() == VitureGen1Variant.C && VitureGen1Variant.C.Other() == VitureGen1Variant.Webxr, "the two ways take turns");
        byte[] off = VitureGen1Protocol.ImuOff(counter: 3, VitureGen1Variant.Webxr);
        Check.That(off[18] == 0 && off[16] == 3, "the stop sends 0, with the message counter");

        Check.That(VitureGen1Protocol.Angles(VitureGen1Protocol.EncodeImu(1.5f, -20, 90)) == new Vec3(1.5, -20, 90), "the angles read back");
        byte[] answer = VitureGen1Protocol.EncodeImu(1, 2, 3);
        answer[1] = 0xFD;
        Check.That(VitureGen1Protocol.Angles(answer) == null, "an answer holds no angles");
        Check.That(VitureGen1Protocol.Angles(VitureGen1Protocol.EncodeImu(1, 2, 3)[..20]) == null, "a short packet holds none");
        Check.That(VitureGen1Protocol.Angles(VitureGen1Protocol.EncodeImu(float.NaN, 0, 0)) == null, "a packet that holds no number is refused");
        Check.That(VitureImuProtocol.ReadFrame(VitureGen1Protocol.EncodeImu(1, 2, 3)) == null, "a first generation packet is not a later VITURE frame");
    }

    private static void Motion()
    {
        ImuSample? level = new VitureGen1Framer().Sample(VitureGen1Protocol.EncodeImu(0, 0, 0), hostNs: 0);
        Check.That(level is ImuSample l && Near(l.Accel.X, 0, 1e-4) && Near(l.Accel.Y, AirImuProtocol.G, 1e-4) && Near(l.Accel.Z, 0, 1e-4)
            && l.Gyro == new Vec3(0, 0, 0), "level reads gravity up, and the first pose has no turn");
        ImuSample? down = new VitureGen1Framer().Sample(VitureGen1Protocol.EncodeImu(0, 30, 0), hostNs: 0);
        Check.That(down is ImuSample d && Near(d.Accel.X, 0, 1e-4) && Near(d.Accel.Y, AirImuProtocol.G * Math.Cos(30 * Rad), 1e-3)
            && Near(d.Accel.Z, AirImuProtocol.G * 0.5, 1e-3), "a 30 degree tilt moves gravity toward +z and keeps its size");

        // 1 degree a sample at 100 Hz is 100 deg/s: heading about y; roll about the head's own z at every heading
        // (pocket-xr/pocket-xr#240).
        Vec3 Rate(Func<int, byte[]> packet)
        {
            var f = new VitureGen1Framer(nominalHz: 100);
            var g = new Vec3(9, 9, 9);
            for (int i = 0; i <= 5; i++)
                if (f.Sample(packet(i), hostNs: (ulong)i * 10_000_000) is ImuSample s) g = s.Gyro;
            return g;
        }
        Vec3 turn = Rate(i => VitureGen1Protocol.EncodeImu(0, 0, i));
        Check.That(Near(turn.Y, 100 * Rad, 0.02) && Math.Abs(turn.X) < 1e-3 && Math.Abs(turn.Z) < 1e-3, $"turning left reads as a turn about up: {turn}");
        foreach (float heading in new float[] { 0, 90, 180, -135 })
        {
            Vec3 roll = Rate(i => VitureGen1Protocol.EncodeImu(i, 0, heading));
            Check.That(Near(roll.Z, -100 * Rad, 0.02) && Math.Abs(roll.X) < 1e-3 && Math.Abs(roll.Y) < 1e-3, $"heading {heading}: rolling is a turn about the head's z: {roll}");
            Quat inHead = VitureGen1Protocol.Orientation(new Vec3(0, 0, heading)).Conjugate * VitureGen1Protocol.Orientation(new Vec3(10, 0, heading));
            Check.That(VitureGen1Protocol.AngleBetween(inHead, Quat.AboutZ(-10 * Rad)) < 1e-3, $"heading {heading}: a roll is about the head's front");
        }

        // Through the fusion: a 30 degree turn to the left in 1 s turns the view left about 30 degrees.
        var fusion = new HeadFusion(Pro.Axes);
        var feed = new VitureGen1Framer(nominalHz: 100);
        ulong ns = 0;
        for (int i = -300; i <= 100; i++)
        {
            if (feed.Sample(VitureGen1Protocol.EncodeImu(0, 0, Math.Max(i, 0) * 0.3f), hostNs: ns) is ImuSample s) fusion.Report(s);
            ns += 10_000_000;
        }
        double yaw = fusion.View().Yaw / Rad;
        Check.That(Near(yaw, 30, 2), $"a 30 degree turn left turns the view about 30 degrees left: {yaw}");

        var other = new VitureGen1Framer();
        byte[] a = new byte[64];
        a[0] = 0xFF;
        a[1] = 0xFD;
        Check.That(other.Sample(a, hostNs: 0) == null && other.Other == 1 && other.Imu == 0, "an answer is no sample, and is counted");
        Check.That(other.Sample(new byte[] { 0x10, 0, 1 }, hostNs: 0) == null && other.Bad == 1, "a stranger is counted as bad");
        Check.That(VitureGen1Framer.TurnRate(Quat.Identity, Quat.Identity, dt: 0.01) == new Vec3(0, 0, 0), "no turn reads as none");
    }

    private static Glasses Viture(int product) => new(name: "VITURE", family: GlassesFamily.Viture, vendor: Glasses.Viture, product: product);
    private static readonly Glasses Pro = Viture(0x101D), Ultra = Viture(0x1104);

    private static void Models()
    {
        Check.That(new[] { 0x1019, 0x101D, 0x1131, 0x1121, 0x1141 }.All(p => Viture(p).IsVitureGen1 && Viture(p).HidImu), "the Pro and Luma ids are first generation");
        Check.That(!Viture(0x1211).IsVitureGen1 && !Viture(0x1201).IsVitureGen1 && !Ultra.IsVitureGen1, "the Beast and the Luma Ultra are not");
        Check.That(!new Glasses(name: "XREAL Air", family: GlassesFamily.Air, vendor: Glasses.Xreal, product: 0x1131).IsVitureGen1, "another maker's same number is not VITURE");
        Check.That(Pro.Axes == HeadFusion.Axes.Aura, "its samples are in head axes");

        // A tester's PC, 25 Dec 2026: the Luma Ultra beside its own microphone, with no HID of its own.
        var usb = new[]
        {
            new UsbDeviceInfo(Glasses.Viture, Glasses.VitureMicrophone, new[] { 1, 3 }, "VITURE Microphone"),
            new UsbDeviceInfo(Glasses.Viture, 0x1104, new[] { 0 }, "VITURE Luma Ultra XR GLASSES"),
        };
        Glasses? found = Glasses.Detect(usb);
        Check.That(found?.IsLumaUltra == true && found?.HidImu == false, "the Luma Ultra has no USB HID head tracking to switch on");
        Check.That(Tour.Support(found) == TourSupport.ScreensOnly && Tour.Support(Pro) == TourSupport.ExperimentalTracking, "and the tour says so");
        string report = GlassesReport.Text("0", "Windows", found, usb, Array.Empty<string>(), Array.Empty<string>(), null, "none");
        Check.That(report.Contains("Head tracking link: none on a PC") && !report.Contains("35CA:1104 \"VITURE Luma Ultra XR GLASSES\": class 0 [VITURE glasses]; head tracking link: USB HID"), "and the report");
    }

    private static void PanelMode()
    {
        // What the tester's Mac listed for the Luma Ultra in 2D, at the sizes that matter.
        var offered = (from h in new[] { 1080, 1200 } from hz in new[] { 60, 90, 120 } select new DisplayMode(1920, h, hz)).ToList();
        var now = new DisplayMode(1920, 1080, 60);
        Check.That(GlassesPanelMode.Better(Ultra, now, offered) == new DisplayMode(1920, 1200, 120), "a Luma Ultra at 1080p 60 Hz is asked for 1200p at 120 Hz");
        Check.That(GlassesPanelMode.Better(Ultra, new DisplayMode(1920, 1200, 60), offered) == null, "one at 1200p is left alone");
        Check.That(GlassesPanelMode.Better(Ultra, new DisplayMode(3840, 1080, 60), offered) == null, "and one in 3D");
        Check.That(GlassesPanelMode.Better(Ultra, new DisplayMode(1280, 720, 60), offered) == null, "and one at a size somebody chose");
        Check.That(GlassesPanelMode.Better(Ultra, now, offered.Where(m => m.Height == 1080).ToList()) == null, "nothing is asked for that Windows does not offer");
        Check.That(GlassesPanelMode.Better(Ultra, new DisplayMode(1920, 1080, 120), new[] { new DisplayMode(1920, 1200, 60) }) == null, "never a slower rate");
        Check.That(GlassesPanelMode.Better(Pro, now, offered) == null, "the Pro is a 1080p pair");
        Check.That(GlassesPanelMode.Better(new Glasses("XREAL One", GlassesFamily.One, Glasses.Xreal, 0x0438), now, offered) == null, "other makers' glasses are left alone");
        Check.That(GlassesPanelMode.Better(null, now, offered) == null, "no glasses, nothing");

        double fov = GlassesOptics.FovYDeg(Ultra), tall = GlassesOptics.FovYDeg(Ultra, 1920, 1200);
        double Across(double fovY, double aspect) => Math.Tan(fovY * Rad / 2) * aspect;
        Check.That(tall > fov && Near(Across(tall, 1920.0 / 1200), Across(fov, 1920.0 / 1080), 1e-9), "1200 tall: the same width of view, and more of it above and below");
        Check.That(GlassesOptics.FovYDeg(Ultra, 1920, 1080) == fov && GlassesOptics.FovYDeg(Ultra, 3840, 1080) == fov, "1080 tall, in 2D and 3D: as before");
        Check.That(GlassesOptics.FovYDeg(new Glasses("XREAL Aura", GlassesFamily.Aura, Glasses.Xreal, 0x0439), 1920, 1200) == 38, "the Aura keeps its own number");
    }
}
