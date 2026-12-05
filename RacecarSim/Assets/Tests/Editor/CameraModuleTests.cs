using NUnit.Framework;
using UnityEngine.Rendering;

/// <summary>
/// When CameraModule renders the color camera itself, and when it cannot render at all.
/// </summary>
public class CameraModuleTests
{
    [TestCase(true, 100, false, false, TestName = "Windowed player reads the automatic render")]
    [TestCase(true, 100, true, true, TestName = "Batch-mode player renders on request")]
    [TestCase(false, 100, false, true, TestName = "Disabled camera renders on request")]
    [TestCase(true, 1, false, true, TestName = "First frame renders on request")]
    public void NeedsExplicitRender(bool cameraEnabled, int frameCount, bool isBatchMode, bool expected)
    {
        Assert.AreEqual(expected, CameraModule.NeedsExplicitRender(cameraEnabled, frameCount, isBatchMode));
    }

    [TestCase(GraphicsDeviceType.Null, false)]
    [TestCase(GraphicsDeviceType.Direct3D11, true)]
    [TestCase(GraphicsDeviceType.Vulkan, true)]
    [TestCase(GraphicsDeviceType.OpenGLCore, true)]
    [TestCase(GraphicsDeviceType.Metal, true)]
    public void CanRenderColorImages(GraphicsDeviceType deviceType, bool expected)
    {
        Assert.AreEqual(expected, CameraModule.CanRenderColorImages(deviceType));
    }

    [Test]
    public void NoGraphicsDeviceWarning_SaysWhatToDo()
    {
        StringAssert.Contains("-nographics", CameraModule.NoGraphicsDeviceWarning);
        StringAssert.Contains("-batchmode alone", CameraModule.NoGraphicsDeviceWarning);
    }
}
