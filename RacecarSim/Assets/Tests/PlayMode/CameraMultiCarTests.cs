using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// In a race, each car's camera renders its own image: a red board in front of one car shows in
/// that car's color image only, and the depth images differ in the same way.
/// </summary>
public class CameraMultiCarTests
{
    [SetUp]
    public void RequireDataDirectory()
    {
        PlayModeLevels.RequireDataDirectory();
    }

    [UnityTearDown]
    public IEnumerator Unload()
    {
        yield return PlayModeLevels.Unload();
    }

    [UnityTest]
    public IEnumerator TwoCars_EachCameraSeesItsOwnView()
    {
        LevelInfo level = PlayModeLevels.Find("Grand Prix 2026");
        yield return PlayModeLevels.Load(level, LevelManagerMode.Race, LevelLaunch.BuildIndex(level, LevelManagerMode.Race), 2);
        Object.FindAnyObjectByType<LevelManager>().enabled = false;
        Racecar first = LevelManager.GetCar(0);
        Racecar second = LevelManager.GetCar(1);
        PlayModeLevels.PlaceOnPad(first, new Vector3(0, 0.5f, 0));
        PlayModeLevels.PlaceOnPad(second, new Vector3(100, 0.5f, 0));

        GameObject board = GameObject.CreatePrimitive(PrimitiveType.Cube);
        board.transform.position = PlayModeLevels.PadCenter + new Vector3(0, 2, 6);
        board.transform.localScale = new Vector3(8, 4, 0.5f);
        board.GetComponent<Renderer>().material.color = Color.red;
        Physics.SyncTransforms();
        yield return new WaitForSeconds(0.5f);
        yield return null;

        Assert.AreNotSame(first.Camera.ColorImage, second.Camera.ColorImage, "one color texture per car");

        float firstRed = CameraMultiCarTests.RedExcess(first.Camera.ColorImageRaw);
        float secondRed = CameraMultiCarTests.RedExcess(second.Camera.ColorImageRaw);
        Assert.Greater(firstRed, secondRed + 20, $"red board in the first car's image only (red excess {firstRed:F1} and {secondRed:F1})");

        float firstNear = CameraMultiCarTests.NearFraction(first.Camera.DepthImage);
        float secondNear = CameraMultiCarTests.NearFraction(second.Camera.DepthImage);
        Assert.Greater(firstNear, secondNear + 0.1f, $"board in the first car's depth image only (near fraction {firstNear:F2} and {secondNear:F2})");
    }

    /// <summary>
    /// Mean of red minus the mean of green and blue over the image (RGBA bytes).
    /// </summary>
    private static float RedExcess(byte[] rgba)
    {
        double sum = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            sum += rgba[i] - (rgba[i + 1] + rgba[i + 2]) / 2.0;
        }
        return (float)(sum / (rgba.Length / 4));
    }

    /// <summary>
    /// Fraction of depth pixels closer than 1 m (100 cm), excluding no-return pixels.
    /// </summary>
    private static float NearFraction(float[][] depth)
    {
        int near = 0;
        int total = 0;
        foreach (float[] row in depth)
        {
            foreach (float value in row)
            {
                total++;
                near += value > 0 && value < 100 ? 1 : 0;
            }
        }
        return (float)near / total;
    }
}
