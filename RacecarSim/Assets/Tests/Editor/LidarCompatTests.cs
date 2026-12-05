using System;
using NUnit.Framework;

/// <summary>
/// LidarCompat: the 720-sample LIDAR scan sent to protocol version 1 (pre-v2.9.2) racecar_core
/// libraries, which read only the first 720 floats of a reply.
/// </summary>
public class LidarCompatTests
{
    /// <summary>
    /// A full 1080-sample scan whose reading at index i is 100 + i cm (smooth, never 0).
    /// </summary>
    private static float[] Ramp1080()
    {
        float[] samples = new float[Lidar.NumSamples];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = 100 + i;
        }
        return samples;
    }

    [Test]
    public void ResampleTo720_Returns720Samples()
    {
        Assert.AreEqual(720, LidarCompat.LegacyNumSamples);
        Assert.AreEqual(720, LidarCompat.ResampleTo720(new float[Lidar.NumSamples]).Length);
    }

    [Test]
    public void ResampleTo720_SampleJIsReadAtJTimesHalfDegree()
    {
        // Legacy index j is at j * 0.5 degrees, which is 1080-sample index j * 1.5
        float[] result = LidarCompat.ResampleTo720(LidarCompatTests.Ramp1080());
        for (int j = 0; j < 720; j++)
        {
            Assert.AreEqual(100 + j * 1.5f, result[j], 1e-3f, $"legacy index {j}");
        }
    }

    [Test]
    public void ResampleTo720_EvenIndicesCopyTheExactAngle()
    {
        float[] samples = new float[Lidar.NumSamples];
        System.Random random = new System.Random(2027);
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = random.Next(0, 3) == 0 ? 0 : 20 + (float)random.NextDouble() * 1000;
        }

        float[] result = LidarCompat.ResampleTo720(samples);
        for (int j = 0; j < 720; j += 2)
        {
            Assert.AreEqual(samples[j * 3 / 2], result[j], $"legacy index {j}");
        }
    }

    [TestCase(0, 0)]
    [TestCase(90, 180)]
    [TestCase(180, 360)]
    [TestCase(270, 540)]
    public void ResampleTo720_KeepsClockwiseOrderStartingForward(int degrees, int legacyIndex)
    {
        // A single object, seen only at one angle
        float[] samples = new float[Lidar.NumSamples];
        samples[degrees * Lidar.NumSamples / 360] = 250;

        float[] result = LidarCompat.ResampleTo720(samples);
        for (int j = 0; j < 720; j++)
        {
            Assert.AreEqual(j == legacyIndex ? 250 : 0, result[j], $"legacy index {j}");
        }
    }

    [Test]
    public void ResampleTo720_DoesNotAverageNoDataIntoAReading()
    {
        // Legacy index 1 (0.5 degrees) lies between 1080-sample indices 1 and 2
        float[] samples = new float[Lidar.NumSamples];
        samples[1] = 0;
        samples[2] = 300;
        samples[4] = 400;
        samples[5] = 0;
        samples[7] = 0;
        samples[8] = 0;

        float[] result = LidarCompat.ResampleTo720(samples);
        Assert.AreEqual(300, result[1]);
        Assert.AreEqual(400, result[3]);
        Assert.AreEqual(0, result[5]);
    }

    [Test]
    public void ResampleTo720_KeepsNoDataAtAnExactAngle()
    {
        float[] samples = LidarCompatTests.Ramp1080();
        samples[3] = 0;

        float[] result = LidarCompat.ResampleTo720(samples);
        Assert.AreEqual(0, result[2]);
    }

    [Test]
    public void ResampleTo720_DoesNotInventAPointBetweenTwoObjects()
    {
        // A near cone edge next to a far wall: no reading halfway between them
        float[] samples = LidarCompatTests.Ramp1080();
        samples[1] = 50;
        samples[2] = 500;

        float[] result = LidarCompat.ResampleTo720(samples);
        Assert.AreEqual(50, result[1]);
    }

    [Test]
    public void ResampleTo720_LeavesA720SampleScanUnchanged()
    {
        float[] legacy = LidarCompat.ResampleTo720(LidarCompatTests.Ramp1080());
        float[] again = LidarCompat.ResampleTo720(legacy);

        CollectionAssert.AreEqual(legacy, again);
        Assert.AreNotSame(legacy, again);
    }

    [Test]
    public void ResampleTo720_DoesNotChangeItsInput()
    {
        float[] samples = LidarCompatTests.Ramp1080();
        samples[2] = 0;
        float[] copy = (float[])samples.Clone();

        LidarCompat.ResampleTo720(samples);
        CollectionAssert.AreEqual(copy, samples);
    }

    [Test]
    public void ResampleTo720_RejectsAnEmptyScan()
    {
        Assert.Throws<ArgumentNullException>(() => LidarCompat.ResampleTo720(null));
        Assert.Throws<ArgumentException>(() => LidarCompat.ResampleTo720(new float[0]));
    }

    [TestCase(1, 720)]
    [TestCase(2, 1080)]
    public void NumSamples_DependsOnProtocolVersion(int version, int expected)
    {
        Assert.AreEqual(expected, LidarCompat.NumSamples(version < 2));
    }

    [Test]
    public void SamplesBytes_SendsLegacyClients720Floats()
    {
        float[] samples = LidarCompatTests.Ramp1080();

        byte[] legacy = LidarCompat.SamplesBytes(samples, true);
        Assert.AreEqual(720 * sizeof(float), legacy.Length);
        float[] decoded = new float[720];
        Buffer.BlockCopy(legacy, 0, decoded, 0, legacy.Length);
        CollectionAssert.AreEqual(LidarCompat.ResampleTo720(samples), decoded);
        Assert.AreEqual(100 + 270, decoded[180], "90 degrees");
    }

    [Test]
    public void SamplesBytes_SendsCurrentClientsEverySample()
    {
        float[] samples = LidarCompatTests.Ramp1080();

        byte[] current = LidarCompat.SamplesBytes(samples, false);
        Assert.AreEqual(Lidar.NumSamples * sizeof(float), current.Length);
        float[] decoded = new float[Lidar.NumSamples];
        Buffer.BlockCopy(current, 0, decoded, 0, current.Length);
        CollectionAssert.AreEqual(samples, decoded);
    }
}
