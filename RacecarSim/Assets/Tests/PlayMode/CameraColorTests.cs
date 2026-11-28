using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

/// <summary>
/// The color image sent to programs shows the scene whenever a graphics device exists, including
/// in batch mode (-batchmode), and without one (-nographics) the log says why it is black.
/// </summary>
public class CameraColorTests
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
    public IEnumerator ColorImage_ShowsTheSceneWhenAGraphicsDeviceExists()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            Assert.Ignore("Needs a graphics device: run the tests without -nographics.");
        }

        Racecar car = null;
        yield return CameraColorTests.LoadCarOnPad(loaded => car = loaded);

        for (int frame = 0; frame < 3; frame++)
        {
            (double mean, double nonzero) = CameraColorTests.Content(car.Camera.ColorImageRaw);
            Debug.Log($"Color image (batch mode {Application.isBatchMode}, {SystemInfo.graphicsDeviceType}): mean {mean:F1}, nonzero {nonzero:P1}");
            Assert.Greater(nonzero, 0.5, $"frame {frame}: most pixels are not black");
            Assert.Greater(mean, 10, $"frame {frame}: mean brightness");
            yield return null;
        }
    }

    [UnityTest]
    public IEnumerator ColorImage_WithoutAGraphicsDevice_WarnsOnce()
    {
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            Assert.Ignore("Runs only without a graphics device (-nographics).");
        }

        // The warning is logged once per process; start from a process that has not warned yet
        typeof(CameraModule).GetField("wasNoGraphicsDeviceWarned", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, false);

        Racecar car = null;
        yield return CameraColorTests.LoadCarOnPad(loaded => car = loaded);

        LogAssert.Expect(LogType.Warning, new Regex("Camera images need a graphics device.*-nographics"));
        _ = car.Camera.ColorImageRaw;
        yield return null;
        _ = car.Camera.ColorImageRaw;
        yield return null;
        LogAssert.NoUnexpectedReceived();
    }

    private static IEnumerator LoadCarOnPad(System.Action<Racecar> loaded)
    {
        LevelInfo level = PlayModeLevels.Find("Demo World");
        yield return PlayModeLevels.Load(level, LevelManagerMode.Exploration, level.BuildIndex);
        Object.FindAnyObjectByType<LevelManager>().enabled = false;
        Racecar car = LevelManager.GetCar();
        PlayModeLevels.PlaceOnPad(car, new Vector3(0, 0.5f, 0));
        yield return new WaitForSeconds(1);
        yield return null;
        loaded(car);
    }

    /// <summary>
    /// Mean of the R, G and B bytes, and the fraction of pixels that are not pure black.
    /// </summary>
    private static (double mean, double nonzero) Content(byte[] rgba)
    {
        long sum = 0;
        int nonzero = 0;
        int pixels = rgba.Length / 4;
        for (int i = 0; i < pixels; i++)
        {
            int r = rgba[4 * i], g = rgba[4 * i + 1], b = rgba[4 * i + 2];
            sum += r + g + b;
            nonzero += r + g + b > 0 ? 1 : 0;
        }
        return (sum / (3.0 * pixels), (double)nonzero / pixels);
    }
}
