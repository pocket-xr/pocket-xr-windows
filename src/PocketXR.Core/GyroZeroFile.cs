using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace PocketXR.Core;

/// <summary>
/// The gyro zeros hold-still calibrations saved, one for each model ("3318:0442"), rad/s in head axes: a small JSON file
/// beside the log, as the Steam Deck app keeps its own.
/// </summary>
public static class GyroZeroFile
{
    public static string DefaultPath => Path.Combine(Log.Shared.Folder, "gyro-zero.json");

    public static string Key(int vendor, int product) => $"{vendor:x4}:{product:x4}";

    /// <summary>The zero saved for [key]; null with none, or when what is there makes no sense.</summary>
    public static Vec3? Load(string key, string path)
    {
        if (!Read(path).TryGetValue(key, out double[]? v) || v is not { Length: 3 }) return null;
        foreach (double x in v)
            if (!double.IsFinite(x) || Math.Abs(x) > HeadFusion.CalMax) return null;
        return new Vec3(v[0], v[1], v[2]);
    }

    /// <summary>Saves [zero] for [key], keeping the others. False when it could not be written.</summary>
    public static bool Save(string key, Vec3 zero, string path)
    {
        try
        {
            Dictionary<string, double[]> all = Read(path);
            all[key] = new[] { zero.X, zero.Y, zero.Z };
            File.WriteAllText(path, JsonSerializer.Serialize(all));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Dictionary<string, double[]> Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <summary>A zero in the log: "0.012 -0.031 0.004 deg/s" (nod, turn, lean).</summary>
    public static string Words(Vec3 zero)
    {
        string D(double v) => (v * 180 / Math.PI).ToString("0.000", CultureInfo.InvariantCulture);
        return $"{D(zero.X)} {D(zero.Y)} {D(zero.Z)} deg/s";
    }
}
