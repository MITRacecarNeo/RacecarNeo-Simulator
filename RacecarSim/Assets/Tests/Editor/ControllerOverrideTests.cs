using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Scripted autograder button presses (ControllerOverride) start on demand, when the program
/// first calls was_pressed for the next button, and then show in is_down and was_released.
/// </summary>
public class ControllerOverrideTests
{
    private GameObject owner;

    [TearDown]
    public void DestroyOverride()
    {
        Object.DestroyImmediate(this.owner);
    }

    [Test]
    public void IsDown_DoesNotStartTheScriptedPress()
    {
        ControllerOverride scripted = this.Create(Controller.Button.A);

        Assert.IsFalse(scripted.IsDown(Controller.Button.A), "is_down before any was_pressed");
        Assert.IsFalse(scripted.WasReleased(Controller.Button.A), "was_released before any was_pressed");
        Assert.IsTrue(scripted.WasPressed(Controller.Button.A), "was_pressed starts the press");
        Assert.IsTrue(scripted.IsDown(Controller.Button.A), "is_down while the started press lasts");
    }

    [Test]
    public void WasPressed_FollowsTheScriptedOrder()
    {
        ControllerOverride scripted = this.Create(Controller.Button.B, Controller.Button.X);

        Assert.IsFalse(scripted.WasPressed(Controller.Button.X), "X is not the next scripted press");
        Assert.IsFalse(scripted.WasPressed(Controller.Button.A), "A is not scripted");
        Assert.IsTrue(scripted.WasPressed(Controller.Button.B), "B is next");
        Assert.IsTrue(scripted.WasPressed(Controller.Button.B), "the same frame reports the same press again");
    }

    [Test]
    public void HeldButton_IsDownWithoutWasPressed()
    {
        ControllerOverride scripted = this.Create();
        typeof(ControllerOverride).GetField("heldButtonUnity", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scripted, Controller.Button.Y);

        Assert.IsTrue(scripted.IsDown(Controller.Button.Y));
        Assert.IsFalse(scripted.WasPressed(Controller.Button.Y), "a held button is never pressed");
    }

    private ControllerOverride Create(params Controller.Button[] presses)
    {
        this.owner = new GameObject("ControllerOverride");
        ControllerOverride scripted = this.owner.AddComponent<ControllerOverride>();
        typeof(ControllerOverride).GetField("buttonPresses", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(scripted, presses);
        return scripted;
    }
}
