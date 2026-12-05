using System;

/// <summary>
/// LIDAR replies for racecar_core protocol version 1 libraries (RacecarSim v2.9.0 and earlier).
/// </summary>
/// <remarks>
/// Since v2.9.2 the LIDAR takes Lidar.NumSamples (1080) samples per rotation, but a protocol
/// version 1 library reads only the first 720 floats of a lidar_get_samples reply and scales
/// angles by 720, so a full reply reaches it as 0-240 degrees stretched over 360. These clients
/// get a 720-sample scan instead, laid out as in v2.9.0: sample j is at j * 0.5 degrees clockwise
/// from the front of the car, in cm, with 0 meaning no data.
/// </remarks>
public static class LidarCompat
{
    /// <summary>
    /// The number of samples per rotation a protocol version 1 library expects.
    /// </summary>
    public const int LegacyNumSamples = 720;

    /// <summary>
    /// Two valid neighbours further apart than this fraction of the nearer one are treated as
    /// different objects, and the nearer reading is kept instead of inventing a point between them.
    /// </summary>
    private const float edgeTolerance = 0.1f;

    /// <summary>
    /// The number of samples per rotation sent to a client.
    /// </summary>
    /// <param name="legacy">True for a protocol version 1 client.</param>
    public static int NumSamples(bool legacy)
    {
        return legacy ? LidarCompat.LegacyNumSamples : Lidar.NumSamples;
    }

    /// <summary>
    /// Packs a scan as the little-endian floats of a lidar_get_samples reply.
    /// </summary>
    /// <param name="samples">The full scan (Lidar.Samples).</param>
    /// <param name="legacy">True for a protocol version 1 client, which gets 720 samples.</param>
    public static byte[] SamplesBytes(float[] samples, bool legacy)
    {
        float[] reply = legacy ? LidarCompat.ResampleTo720(samples) : samples;
        int count = LidarCompat.NumSamples(legacy);
        byte[] bytes = new byte[sizeof(float) * count];
        Buffer.BlockCopy(reply, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>
    /// Resamples a full clockwise scan to 720 samples over 360 degrees (0.5 degree spacing).
    /// </summary>
    /// <remarks>
    /// Legacy sample j is at position j * N / 720 in an N-sample scan (j * 1.5 for 1080). An exact
    /// position is copied, so a 0 (no data) there stays 0. Between two samples, a 0 neighbour is
    /// ignored rather than averaged in; two valid neighbours are interpolated if they are on the
    /// same surface, otherwise the nearer reading (or, halfway, the closer distance) is kept.
    /// A 720-sample scan is returned unchanged (as a copy). The input is not modified.
    /// </remarks>
    /// <param name="samples">The scan, starting at the front of the car and going clockwise.</param>
    /// <returns>A new array of 720 samples.</returns>
    public static float[] ResampleTo720(float[] samples)
    {
        if (samples == null)
        {
            throw new ArgumentNullException(nameof(samples));
        }
        if (samples.Length == 0)
        {
            throw new ArgumentException("The scan has no samples.", nameof(samples));
        }

        int count = samples.Length;
        float[] result = new float[LidarCompat.LegacyNumSamples];
        for (int j = 0; j < result.Length; j++)
        {
            // Integer arithmetic keeps exact angles exact
            long scaled = (long)j * count;
            int before = (int)(scaled / LidarCompat.LegacyNumSamples);
            int remainder = (int)(scaled % LidarCompat.LegacyNumSamples);
            if (remainder == 0)
            {
                result[j] = samples[before];
                continue;
            }

            float weight = (float)remainder / LidarCompat.LegacyNumSamples;
            result[j] = LidarCompat.Between(samples[before], samples[(before + 1) % count], weight);
        }
        return result;
    }

    /// <summary>
    /// The reading at a fraction of the way from one sample to the next, where 0 means no data.
    /// </summary>
    private static float Between(float a, float b, float weight)
    {
        if (a == 0 || b == 0)
        {
            return a == 0 ? b : a;
        }

        float near = Math.Min(a, b);
        if (Math.Abs(a - b) <= LidarCompat.edgeTolerance * near)
        {
            return a + (b - a) * weight;
        }

        // Different objects: take the closer angle, or the closer object when exactly halfway
        if (weight < 0.5f)
        {
            return a;
        }
        if (weight > 0.5f)
        {
            return b;
        }
        return near;
    }
}
