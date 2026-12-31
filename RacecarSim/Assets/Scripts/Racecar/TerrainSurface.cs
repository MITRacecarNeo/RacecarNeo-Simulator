using UnityEngine;

/// <summary>
/// Gives the ground collider it sits on its own floor behavior: how hard a car on it slows down at
/// speed 0 and how well its tires grip. Ground without one is the default floor.
/// </summary>
public class TerrainSurface : MonoBehaviour
{
    #region Constants
    /// <summary>
    /// Range of the stop decelerations (in m/s^2) the wheel model stays stable in.
    /// </summary>
    public const float MinStopDeceleration = 0.2f;
    public const float MaxStopDeceleration = 5.0f;

    /// <summary>
    /// Range of the grip scales the wheel model stays stable in.
    /// </summary>
    public const float MinGrip = 0.1f;
    public const float MaxGrip = 1.5f;
    #endregion

    #region Public Interface
    /// <summary>
    /// The part of the car's deceleration at speed 0 that does not depend on speed (in m/s^2), while
    /// rolling forward. The default floor's is Drive.DefaultStopDeceleration.
    /// </summary>
    public float ForwardStopDeceleration
    {
        get { return this.forwardStopDeceleration; }
        set { this.forwardStopDeceleration = Mathf.Clamp(value, TerrainSurface.MinStopDeceleration, TerrainSurface.MaxStopDeceleration); }
    }

    /// <summary>
    /// ForwardStopDeceleration while rolling backward.
    /// </summary>
    public float ReverseStopDeceleration
    {
        get { return this.reverseStopDeceleration; }
        set { this.reverseStopDeceleration = Mathf.Clamp(value, TerrainSurface.MinStopDeceleration, TerrainSurface.MaxStopDeceleration); }
    }

    /// <summary>
    /// Tire grip along the wheel, as a fraction of the default floor's.
    /// </summary>
    public float ForwardGrip
    {
        get { return this.forwardGrip; }
        set { this.forwardGrip = Mathf.Clamp(value, TerrainSurface.MinGrip, TerrainSurface.MaxGrip); }
    }

    /// <summary>
    /// Tire grip across the wheel, as a fraction of the default floor's.
    /// </summary>
    public float SidewaysGrip
    {
        get { return this.sidewaysGrip; }
        set { this.sidewaysGrip = Mathf.Clamp(value, TerrainSurface.MinGrip, TerrainSurface.MaxGrip); }
    }
    #endregion

    private float forwardStopDeceleration = Drive.DefaultStopDeceleration;
    private float reverseStopDeceleration = Drive.DefaultStopDeceleration;
    private float forwardGrip = 1;
    private float sidewaysGrip = 1;
}
