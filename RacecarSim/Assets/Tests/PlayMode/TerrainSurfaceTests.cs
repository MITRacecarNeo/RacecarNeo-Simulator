using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// A TerrainSurface on the ground changes how the car stops and grips; ground without one, or with
/// one left at its defaults, drives like the default floor.
/// </summary>
public class TerrainSurfaceTests
{
    private const float runTimeScale = 4;

    private Racecar car;
    private Rigidbody body;

    /// <summary>
    /// The car's speed (in m/s) when StopFrom stopped it.
    /// </summary>
    private float stopSpeed;

    [SetUp]
    public void RequireDataDirectory()
    {
        PlayModeLevels.RequireDataDirectory();
    }

    [UnitySetUp]
    public IEnumerator LoadLevel()
    {
        LevelInfo level = PlayModeLevels.Find("Demo World");
        yield return PlayModeLevels.Load(level, LevelManagerMode.Exploration, level.BuildIndex);
        Object.FindAnyObjectByType<LevelManager>().enabled = false;
        this.car = LevelManager.GetCar();
        this.body = this.car.GetComponent<Rigidbody>();
        Time.timeScale = TerrainSurfaceTests.runTimeScale;
    }

    [UnityTearDown]
    public IEnumerator Unload()
    {
        yield return PlayModeLevels.Unload();
    }

    [UnityTest]
    public IEnumerator Defaults_StopLikeGroundWithoutASurface()
    {
        float[] distance = new float[2];
        yield return this.StopFrom(1, value => distance[0] = value);
        this.AddSurface();
        yield return this.StopFrom(1, value => distance[1] = value);
        Assert.AreEqual(distance[0], distance[1], 0.01f * distance[0]);
    }

    /// <summary>
    /// The car stops where its surface's deceleration and the wheel damping bring it to rest, each
    /// direction by its own value.
    /// </summary>
    [UnityTest]
    public IEnumerator StopDeceleration_SetsTheStoppingDistance([Values(0.6f, 0.8f, 1.5f)] float deceleration, [Values(1f, -1f)] float speed)
    {
        TerrainSurface surface = this.AddSurface();
        surface.ForwardStopDeceleration = speed > 0 ? deceleration : TerrainSurface.MaxStopDeceleration;
        surface.ReverseStopDeceleration = speed < 0 ? deceleration : TerrainSurface.MaxStopDeceleration;
        float distance = 0;
        yield return this.StopFrom(speed, value => distance = value);
        float expected = (float)TerrainEstimator.StopDistance(this.stopSpeed, deceleration);
        Debug.Log($"Stop at {deceleration} m/s^2 from {this.stopSpeed:F3} m/s: {distance:F3} m, expected {expected:F3} m");
        Assert.AreEqual(expected, distance, 0.05f * expected);
    }

    [UnityTest]
    public IEnumerator SidewaysGrip_WidensATurnAndReturnsOffTheSurface()
    {
        float[] rate = new float[3];
        yield return this.TurnRate(value => rate[0] = value);
        TerrainSurface surface = this.AddSurface();
        surface.SidewaysGrip = 0.3f;
        yield return this.TurnRate(value => rate[1] = value);
        WheelCollider wheel = this.car.Drive.WheelColliders[0];
        float slippery = wheel.sidewaysFriction.stiffness;

        // Other ground, without a surface
        GameObject.Find("TestPad").name = "SlipperyPad";
        GameObject.Find("SlipperyPad").SetActive(false);
        yield return this.TurnRate(value => rate[2] = value);

        Debug.Log($"Turn rate: default {rate[0]:F2}, grip 0.3 {rate[1]:F2}, default again {rate[2]:F2} rad/s");
        Assert.Less(rate[1], 0.85f * rate[0], "turns wider with less grip");
        Assert.AreEqual(rate[0], rate[2], 0.05f * rate[0], "turns as before on the default floor");
        Assert.AreEqual(0.3f, slippery / wheel.sidewaysFriction.stiffness, 1e-3f);
    }

    /// <summary>
    /// Puts a surface on the test pad, before the car first touches it with one.
    /// </summary>
    private TerrainSurface AddSurface()
    {
        GameObject old = GameObject.Find("TestPad");
        if (old != null)
        {
            old.name = "OldPad";
            old.SetActive(false);
        }
        PlayModeLevels.PlaceOnPad(this.car, new Vector3(0, 0.5f, 0));
        return GameObject.Find("TestPad").AddComponent<TerrainSurface>();
    }

    /// <summary>
    /// Drives straight at a speed (in m/s), then measures the distance to stop (in m).
    /// </summary>
    private IEnumerator StopFrom(float speed, System.Action<float> result)
    {
        PlayModeLevels.PlaceOnPad(this.car, new Vector3(0, 0.5f, 0));
        yield return new WaitForSeconds(1);
        this.car.Drive.MaxSpeed = 1;
        this.car.Drive.Speed = speed * 10 / Drive.FullCommandSpeed;
        yield return new WaitForSeconds(3);
        this.car.Drive.Speed = 0;
        this.stopSpeed = this.body.linearVelocity.magnitude / 10;
        Vector3 start = this.body.position;
        yield return new WaitForSeconds(2);
        Assert.Less(this.body.linearVelocity.magnitude, 0.05f, "stopped");
        result((this.body.position - start).magnitude / 10);
    }

    /// <summary>
    /// Yaw rate (in rad/s) on a full-lock circle at 2 m/s.
    /// </summary>
    private IEnumerator TurnRate(System.Action<float> result)
    {
        PlayModeLevels.PlaceOnPad(this.car, new Vector3(0, 0.5f, 0));
        yield return new WaitForSeconds(1);
        this.car.Drive.MaxSpeed = 1;
        this.car.Drive.Speed = 0.5f;
        this.car.Drive.Angle = 1;
        yield return new WaitForSeconds(3);
        float sum = 0;
        const int steps = 100;
        for (int i = 0; i < steps; i++)
        {
            yield return new WaitForFixedUpdate();
            sum += Mathf.Abs(this.body.angularVelocity.y);
        }
        result(sum / steps);
    }
}
