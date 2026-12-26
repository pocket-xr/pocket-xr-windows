using System;
using System.Buffers.Binary;

namespace PocketXR.Core;

/// <summary>
/// The head pose from a separate program that reads the glasses through their maker's own software, for glasses whose
/// motion Pocket XR cannot read itself (the VITURE Luma Ultra). One UDP datagram a pose on this PC only: OpenTrack's six
/// little endian doubles x, y, z, yaw, pitch, roll, then a u32 count that is not needed. The Steam Deck's app reads the
/// same (pocketxr/xrdriver.py, measured there on a Luma Ultra with XR Linux Driver), and the Mac's is to.
///
/// The angles are degrees about north, west and up: yaw positive turns left, pitch positive looks down. Orientation
/// turns them into HeadFusion's: world from head, x right, y up, z back. The position is not used on Windows yet.
/// </summary>
public static class PoseProtocol
{
    public const int Port = 4242;
    public const int PacketBytes = 48;

    /// <summary>The columns in north, west, up of the head's axes.</summary>
    private static readonly Quat Frame = new(0.5, 0.5, -0.5, -0.5);

    /// <summary>The head's orientation in one datagram, or null when it is not one.</summary>
    public static Quat? Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < PacketBytes) return null;
        Span<double> v = stackalloc double[6];
        for (int i = 0; i < 6; i++)
        {
            v[i] = BinaryPrimitives.ReadDoubleLittleEndian(data[(i * 8)..]);
            if (!double.IsFinite(v[i])) return null;
        }
        return Orientation(v[3], v[4], v[5]);
    }

    public static Quat Orientation(double yawDeg, double pitchDeg, double rollDeg)
    {
        double y = yawDeg * Math.PI / 360, p = pitchDeg * Math.PI / 360, r = rollDeg * Math.PI / 360;
        Quat q = new Quat(Math.Cos(y), 0, 0, Math.Sin(y)) * new Quat(Math.Cos(p), 0, Math.Sin(p), 0) * new Quat(Math.Cos(r), Math.Sin(r), 0, 0);
        return (Frame.Conjugate * q * Frame).Normalized;
    }
}
