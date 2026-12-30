using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PocketXR.Core;

/// <summary>The newest fused head sample, for the pose chain (HeadPose): everything read under the fusion's lock at once.</summary>
public record struct HeadSample
{
    /// <summary>The head relative to the recentred forward (x right, y up, z back).</summary>
    public Quat Orientation;
    /// <summary>The gyro's rate with the learnt bias taken out, in the head's own axes, rad/s.</summary>
    public Vec3 Rate;
    /// <summary>
    /// When the sample was taken, on the host's clock (HeadFusion.SystemUptime), seconds: the glasses' own time stamp
    /// carried over by ImuClock, so a burst of reports is not all stamped with the burst's arrival.
    /// </summary>
    public double HostTime;
    /// <summary>How many recentres the fusion has made: a change means the orientation's frame jumped.</summary>
    public int Recentres;

    public HeadSample(Quat orientation, Vec3 rate, double hostTime, int recentres)
    {
        Orientation = orientation;
        Rate = rate;
        HostTime = hostTime;
        Recentres = recentres;
    }
}

/// <summary>
/// How a hold-still calibration ended: taken, or not because the glasses moved. [Mean] is what the gyro read, rad/s in
/// head axes; [SpreadDeg] the widest axis's spread, deg/s.
/// </summary>
public readonly record struct GyroCalibration(bool Ok, Vec3 Mean, double SpreadDeg);

/// <summary>
/// Head orientation from gyro and accelerometer: a small complementary filter, ported as it is from Pocket XR for
/// Steam Deck's fusion.py (tuned there on Mike's Aura, 11 and 12 November 2026).
///
/// Head axes are x right, y up, z back. The Aura's sensor already uses them; the One family is x right, y down, z front
/// (Pocket XR's AxisMap), so its y and z are negated.
/// </summary>
public sealed class HeadFusion
{
    public enum Axes
    {
        Aura,
        One,
    }

    private static Vec3 Sign(Axes axes) => axes == Axes.Aura ? new Vec3(1, 1, 1) : new Vec3(1, -1, -1);

    internal const double Kp = 1.0; // how hard tilt follows gravity, 1/s
    internal const int RestBlock = 500; // reports, half a second at 1 kHz
    // A worn head turning slowly once passed an older test and was learnt as bias (the windows crept sideways), so the
    // bias is learnt only from two seconds of real stillness: four quiet half seconds in a row, each axis's mean under
    // 1 deg/s (3 on glasses not calibrated on board) and its spread under 0.6 deg/s.
    internal const double RestSd = 0.6 * Math.PI / 180;
    internal const double RestMaxAura = 1.0 * Math.PI / 180;
    internal const double RestMaxOther = 3.0 * Math.PI / 180;
    internal const int RestRun = 4;
    internal const double RestGain = 0.5;
    internal const double FirstRecentreS = 5.0;
    // Hold-still calibration, as on the Steam Deck (fusion.py): the glasses lie still for CalS and the gyro's mean becomes
    // its zero, saved for those glasses (GyroZeroFile). Taken only if nothing moved: each axis's spread under CalSd
    // (CalSdAir for the Air family, which spread 0.05 deg/s lying still on a tester's XBX A01+) and its mean under CalMax.
    public const double CalS = 4.0;
    internal const double CalSd = 2.0 * Math.PI / 180;
    internal const double CalSdAir = 0.15 * Math.PI / 180;
    internal const double CalMax = 5.0 * Math.PI / 180;
    internal const int CalMinReports = 200;
    // Once calibrated, only half seconds as quiet as lying still, and close to the zero already known, refine it: a worn
    // head never does (on the Deck a worn head's sway kept moving a good zero).
    internal const double RestSdCalibrated = 0.2 * Math.PI / 180;
    internal const double RestNearCalibrated = 0.3 * Math.PI / 180;
    /// <summary>Looking nearly straight up or down, the forward's heading is noise: the head's right side gives it instead.</summary>
    internal const double NearVerticalDeg = 80.0;

    /// <summary>
    /// The host's clock, seconds: what the Mac reads as ProcessInfo.processInfo.systemUptime. Samples' arrival and
    /// HeadPose.DrawPose's now are both on it.
    /// </summary>
    public static double SystemUptime => (double)Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private readonly object gate = new();
    private readonly Vec3 sign;
    private readonly double restMax;
    private Quat q = Quat.Identity; // world from head
    private Quat reference = Quat.Identity; // the recentre
    private ulong? lastTs;
    private ulong firstTs = 0;
    private Vec3 bias = new(0, 0, 0);
    private Vec3 biasSum = new(0, 0, 0);
    private Vec3 biasSq = new(0, 0, 0);
    private int biasN = 0;
    private readonly List<Vec3> restRunMeans = new();
    private double? gMag;
    private bool wantRecentre = true;
    private double recentreYaw = 0.0;
    // The pitch the last recentre took as straight ahead, radians (0 on the horizon), and whether the recentre that
    // waits was asked for by the user (it decides the pitch again) or is the fusion's own (it keeps the pitch).
    private double refPitch = 0.0;
    private bool recentreSetsTilt = false;
    private bool recentreFollowsTilt = false;
    private double recentreMiddlePitch = 0.0;
    private readonly double calSd;
    private double trim = 0.0; // radians a second the screens turn left, against a slow drift (SetTrim)
    // While a hold-still calibration runs: its end on the glasses' clock (null until its first report) and its sums.
    private bool calibrating = false;
    private ulong? calEnd;
    private Vec3 calSum = Vec3.Zero;
    private Vec3 calSq = Vec3.Zero;
    private int calN = 0;
    private readonly ImuClock clock = new();
    private HeadSample? newest;
    private double? poseAt; // when the last ReportPose came
    private Action<HeadSample>? sink;

    /// <summary>Recentres made so far (the first sample's and the one when the bias is first known count too).</summary>
    public int Recentres { get; private set; }

    /// <summary>The pitch the last recentre took as straight ahead, degrees up; 0 on the horizon.</summary>
    public double RecentrePitchDeg
    {
        get
        {
            lock (gate)
            {
                return refPitch * 180 / Math.PI;
            }
        }
    }

    public int Count { get; private set; }
    public bool BiasReady { get; private set; }
    public int RestBlocks { get; private set; }
    public Vec3 LastGyro { get; private set; } = new(0, 0, 0);
    /// <summary>A hold-still calibration's zero is in use: this session's, or one saved for these glasses.</summary>
    public bool Calibrated { get; private set; }

    /// <summary>The gyro's zero in use now (what it reads lying still), rad/s in head axes.</summary>
    public Vec3 GyroZero
    {
        get
        {
            lock (gate)
            {
                return bias;
            }
        }
    }

    /// <summary>
    /// [zero] is the gyro zero an earlier calibration saved for these glasses (GyroZeroFile), used from the start;
    /// [airFamily] holds a calibration to the Air family's own stillness.
    /// </summary>
    public HeadFusion(Axes axes, Vec3? zero = null, bool airFamily = false)
    {
        sign = Sign(axes);
        restMax = axes == Axes.Aura ? RestMaxAura : RestMaxOther;
        calSd = airFamily ? CalSdAir : CalSd;
        if (zero is Vec3 z)
        {
            bias = z;
            BiasReady = true;
            Calibrated = true;
        }
    }

    /// <summary>
    /// The drift trim: the screens turn [degPerMin] degrees a minute to the left (negative: right), against a slow
    /// drift the zero does not take out. Pierre Zammit asked for it on the Steam Deck (November 2026) and on Windows
    /// (30 Dec 2026, XBX A01+).
    /// </summary>
    public void SetTrim(double degPerMin)
    {
        lock (gate)
        {
            trim = double.IsFinite(degPerMin) ? degPerMin * Math.PI / 180 / 60 : 0;
        }
    }

    /// <summary>Starts a hold-still calibration (CalS seconds of reports); TakeCalibration gives its result.</summary>
    public void StartCalibration()
    {
        lock (gate)
        {
            calibrating = true;
            calEnd = null;
            calSum = Vec3.Zero;
            calSq = Vec3.Zero;
            calN = 0;
            calResult = null;
        }
    }

    private GyroCalibration? calResult;

    /// <summary>The result of the calibration that has just ended, once; null while it runs and when there is none.</summary>
    public GyroCalibration? TakeCalibration()
    {
        lock (gate)
        {
            GyroCalibration? r = calResult;
            calResult = null;
            return r;
        }
    }

    /// <summary>One report of a running calibration (the lock is held).</summary>
    private void CalibrateStep(Vec3 g, ulong ts)
    {
        calEnd ??= ts + (ulong)(CalS * 1e9);
        calSum += g;
        calSq += g * g;
        calN += 1;
        if (ts < calEnd) return;
        calibrating = false;
        double n = calN;
        Vec3 mean = calSum / n;
        Vec3 variance = calSq / n - mean * mean;
        double spread = Math.Sqrt(Math.Max(0, Math.Max(variance.X, Math.Max(variance.Y, variance.Z))));
        double most = Math.Max(Math.Abs(mean.X), Math.Max(Math.Abs(mean.Y), Math.Abs(mean.Z)));
        bool ok = calN >= CalMinReports && spread < calSd && most < CalMax;
        if (ok)
        {
            bias = mean;
            BiasReady = true;
            Calibrated = true;
            restRunMeans.Clear();
        }
        calResult = new GyroCalibration(ok, mean, spread * 180 / Math.PI);
    }

    /// <summary>
    /// One sample from the glasses, which arrived at [arrived] on the host's clock (seconds, the clock HeadPose's
    /// DrawPose is called with). Left out, it is now (SystemUptime).
    /// </summary>
    public void Report(ImuSample s, double? arrived = null)
    {
        double arrivedS = arrived ?? SystemUptime;
        Vec3 g = s.Gyro * sign;
        Vec3 a = s.Accel * sign;
        HeadSample? made = null;
        Action<HeadSample>? to = null;
        lock (gate)
        {
            if (Integrate(s, g, a))
            {
                long host = clock.ToHost(deviceNs: unchecked((long)s.TimestampNs), arrivedNs: (long)(arrivedS * 1e9));
                var sample = new HeadSample(
                    orientation: Relative(), rate: LastGyro, hostTime: (double)host / 1e9,
                    recentres: Recentres);
                newest = sample;
                made = sample;
                to = sink;
            }
        }
        // Outside the lock, so the receiver may call back into the fusion.
        if (made is HeadSample done && to != null) to(done);
    }

    /// <summary>
    /// The head's orientation from a source that already gives it (PoseProtocol): world from head. There is nothing to
    /// fuse and no bias to learn; the recentre and the view work on it as on the fusion's own.
    /// </summary>
    public void ReportPose(Quat orientation, double? arrived = null)
    {
        double now = arrived ?? SystemUptime;
        HeadSample made;
        Action<HeadSample>? to;
        lock (gate)
        {
            double dt = poseAt is double last ? now - last : double.PositiveInfinity;
            // Poses that arrive in one go have no time between them: the rate stays until one that has.
            if (dt >= 0.1 || dt < 0) LastGyro = Vec3.Zero;
            else if (dt >= 0.001) LastGyro = VitureGen1Framer.TurnRate(q, orientation, dt);
            Count += 1;
            q = orientation.Normalized;
            poseAt = now;
            BiasReady = true;
            if (wantRecentre)
            {
                ApplyRecentre();
                wantRecentre = false;
            }
            made = new HeadSample(orientation: Relative(), rate: LastGyro, hostTime: now, recentres: Recentres);
            newest = made;
            to = sink;
        }
        to?.Invoke(made);
    }

    /// <summary>The fusion's step for one sample (the lock is held). True when the orientation moved on with it.</summary>
    private bool Integrate(ImuSample s, Vec3 g, Vec3 a)
    {
        Count += 1;
        if (lastTs is not ulong last)
        {
            lastTs = s.TimestampNs;
            firstTs = s.TimestampNs;
            LevelFrom(a);
            return false;
        }
        double dt = (double)unchecked((long)(s.TimestampNs - last)) / 1e9;
        lastTs = s.TimestampNs;
        if (!(dt > 0 && dt < 0.05)) return false;
        double an = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
        gMag = gMag is double old ? 0.999 * old + 0.001 * an : an;
        if (calibrating) CalibrateStep(g, s.TimestampNs);
        LearnBias(g, s.TimestampNs);
        Vec3 w = g - bias;
        LastGyro = w;
        // Tilt: the accelerometer reads the reaction to gravity, "up", in head axes.
        if (an > 0 && gMag is double gm && Math.Abs(an / gm - 1) < 0.1)
        {
            Vec3 upEst = q.Conjugate.Rotate(new Vec3(0, 1, 0));
            Vec3 am = a / an;
            var e = new Vec3(
                am.Y * upEst.Z - am.Z * upEst.Y,
                am.Z * upEst.X - am.X * upEst.Z,
                am.X * upEst.Y - am.Y * upEst.X);
            w += Kp * e;
        }
        double half = 0.5 * dt;
        q = (q * new Quat(1, w.X * half, w.Y * half, w.Z * half)).Normalized;
        // The head turned right is the screens turned left.
        if (trim != 0) q = (Quat.AboutY(-trim * dt) * q).Normalized;
        if (wantRecentre)
        {
            ApplyRecentre();
            wantRecentre = false;
        }
        return true;
    }

    /// <summary>
    /// Makes the head's heading straight ahead (the lock is held). A recentre the user asked for that follows the
    /// tilt takes the head's pitch as straight ahead too, however small, never the roll; the fusion's own recentres keep
    /// the pitch the last one took. Up to 0.4.33 a pitch within 15 degrees of level was left out, as the Steam Deck app
    /// did up to 0.7.1: Pierre Zammit found both moved the screens only sideways (22 Nov and 30 Dec 2026).
    /// </summary>
    private void ApplyRecentre()
    {
        Vec3 f = q.Rotate(new Vec3(0, 0, -1));
        double headPitch = Math.Asin(HeadMath.Min(1.0, HeadMath.Max(-1.0, f.Y)));
        if (recentreSetsTilt)
        {
            refPitch = recentreFollowsTilt ? headPitch - recentreMiddlePitch : 0;
            recentreSetsTilt = false;
        }
        double yaw = q.Yaw;
        if (Math.Abs(headPitch) >= NearVerticalDeg * Math.PI / 180)
        {
            // up x right: where the head faces along the floor.
            Vec3 r = q.Rotate(new Vec3(1, 0, 0));
            double sideLength = Math.Sqrt(r.Z * r.Z + r.X * r.X);
            if (sideLength >= 0.2) yaw = Math.Atan2(-r.Z, r.X);
        }
        Quat turn = Quat.AboutY(yaw - recentreYaw);
        reference = refPitch == 0 ? turn : (turn * Quat.AboutX(refPitch)).Normalized;
        Recentres += 1;
    }

    private void LearnBias(Vec3 g, ulong ts)
    {
        biasSum += g;
        biasSq += g * g;
        biasN += 1;
        if (biasN < RestBlock) return;
        double n = (double)biasN;
        Vec3 mean = biasSum / n;
        Vec3 variance = biasSq / n - mean * mean;
        var sd = new Vec3(
            Math.Sqrt(HeadMath.Max(0, variance.X)), Math.Sqrt(HeadMath.Max(0, variance.Y)),
            Math.Sqrt(HeadMath.Max(0, variance.Z)));
        biasSum = Vec3.Zero;
        biasSq = Vec3.Zero;
        biasN = 0;
        double sdMax = Math.Max(sd.X, Math.Max(sd.Y, sd.Z));
        Vec3 off = Calibrated ? mean - bias : mean;
        double offMax = Calibrated ? RestNearCalibrated : restMax;
        if (!(sdMax < (Calibrated ? RestSdCalibrated : RestSd)
            && Math.Abs(off.X) < offMax && Math.Abs(off.Y) < offMax && Math.Abs(off.Z) < offMax))
        {
            restRunMeans.Clear();
            return;
        }
        restRunMeans.Add(mean);
        if (restRunMeans.Count < RestRun) return;
        Vec3 total = Vec3.Zero;
        foreach (Vec3 m in restRunMeans) total += m;
        Vec3 runMean = total / (double)restRunMeans.Count;
        restRunMeans.Clear();
        double gain = BiasReady ? RestGain : 1.0; // the first two still seconds are taken as they are
        bias += gain * (runMean - bias);
        RestBlocks += 1;
        if (!BiasReady)
        {
            BiasReady = true;
            if ((double)unchecked(ts - firstTs) / 1e9 < FirstRecentreS) wantRecentre = true;
        }
    }

    /// <summary>Starts with tilt from gravity, yaw zero.</summary>
    private void LevelFrom(Vec3 a)
    {
        double n = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
        if (!(n > 0)) return;
        Vec3 up = a / n;
        double c = up.Y;
        var axis = new Vec3(-up.Z, 0, up.X); // up x (0, 1, 0)
        double s = Math.Sqrt(axis.X * axis.X + axis.Z * axis.Z);
        if (s < 1e-6)
        {
            q = c > 0 ? Quat.Identity : new Quat(0, 1, 0, 0);
            return;
        }
        double ang = Math.Atan2(s, c);
        double k = Math.Sin(ang / 2) / s;
        q = new Quat(Math.Cos(ang / 2), axis.X * k, 0, axis.Z * k).Normalized;
    }

    /// <summary>
    /// The head's heading becomes straight ahead, with the view turned [yawDeg] (left positive), so the panels' middle
    /// comes in front of the head. With [followTilt] the head's pitch becomes straight ahead too, however small, so the
    /// screens come to where the head looks; [middlePitchDeg] is how far screens moved by hand put their middle above
    /// (below: negative) straight ahead, and that middle is what comes in front. With [keepTilt] only the heading
    /// changes: the pitch the last recentre took stays (RecentreHeight). Takes effect with the next sample.
    /// </summary>
    public void Recentre(double yawDeg = 0, bool followTilt = false, bool keepTilt = false, double middlePitchDeg = 0)
    {
        lock (gate)
        {
            recentreYaw = yawDeg * Math.PI / 180;
            recentreFollowsTilt = followTilt;
            recentreMiddlePitch = double.IsFinite(middlePitchDeg) ? middlePitchDeg * Math.PI / 180 : 0;
            recentreSetsTilt = !keepTilt;
            wantRecentre = true;
        }
    }

    /// <summary>The newest sample: orientation, rate and host time together. Null before the second report.</summary>
    public HeadSample? Latest()
    {
        lock (gate)
        {
            return newest;
        }
    }

    /// <summary>
    /// Every sample from now on is also handed to [receiver], on the thread that reports (HeadPose's predictor needs
    /// each one, not only the newest). One receiver at a time; null stops it.
    /// </summary>
    public void SetSampleSink(Action<HeadSample>? receiver)
    {
        lock (gate)
        {
            sink = receiver;
        }
    }

    /// <summary>The head's orientation relative to the recentred forward.</summary>
    public Quat View()
    {
        lock (gate)
        {
            return Relative();
        }
    }

    /// <summary>
    /// The head relative to the recentre (the lock is held): its turn since the recentre, then its pitch less the pitch
    /// the recentre took as straight ahead, about the head's own sideways axis. The recentre's pitch used to be one
    /// fixed turn about the axis that was sideways at the recentre, so after a recentre with the head tilted a turn to
    /// the side leant the screens (dann1551, Windows 0.4.25): 27 degrees after a 90 degree turn at 25 degrees up.
    /// </summary>
    private Quat Relative()
    {
        Quat turned = (reference.Conjugate * q).Normalized;
        if (refPitch == 0) return turned;
        // reference = turn * AboutX(refPitch), so turned = AboutX(-refPitch) * h with h the head after the turn alone.
        Quat h = (Quat.AboutX(refPitch) * turned).Normalized;
        double heading = Heading(h);
        return (Quat.AboutY(heading) * Quat.AboutX(-refPitch) * Quat.AboutY(-heading) * h).Normalized;
    }

    /// <summary>Where [h] faces along the floor, radians; from its sideways axis when it looks nearly straight up or down.</summary>
    private static double Heading(Quat h)
    {
        Vec3 f = h.Rotate(new Vec3(0, 0, -1));
        if (Math.Abs(f.Y) >= Math.Sin(NearVerticalDeg * Math.PI / 180))
        {
            Vec3 r = h.Rotate(new Vec3(1, 0, 0));
            if (Math.Sqrt(r.Z * r.Z + r.X * r.X) >= 0.2) return Math.Atan2(-r.Z, r.X);
        }
        return Math.Atan2(-f.X, -f.Z);
    }
}
