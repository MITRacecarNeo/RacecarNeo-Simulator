using System;
using UnityEngine;

/// <summary>
/// A key point in a race such as a checkpoint or finish line.
/// </summary>
public class KeyPoint : MonoBehaviour, IComparable<KeyPoint>
{
    #region Set in Unity Editor
    /// <summary>
    /// The type of key point (start, checkpoint, etc.).
    /// </summary>
    [SerializeField]
    private KeyPointType type;

    /// <summary>
    /// The index of the checkpoint. Not used for finish line.
    /// </summary>
    [SerializeField]
    private int checkpointIndex = 0;

    /// <summary>
    /// When true, a car counts only while moving along the key point's forward direction, so a
    /// line crossed backward does not count.
    /// </summary>
    [SerializeField]
    private bool oneWay = false;
    #endregion

    #region Public Interface
    /// <summary>
    /// The types of key points in a race.
    /// </summary>
    public enum KeyPointType
    {
        Start,
        Checkpoint,
        Finish
    }

    /// <summary>
    /// The type of key point (start, checkpoint, etc.).
    /// </summary>
    public KeyPointType Type { get { return this.type; } }

    public int CompareTo(KeyPoint other)
    {
        // Ordered as start, checkpoints (by index order), finish
        if (this.Type != other.Type)
        {
            return this.Type - other.Type;
        }
        return this.checkpointIndex - other.checkpointIndex;
    }
    #endregion

    private void OnTriggerEnter(Collider other)
    {
        Racecar car = other.attachedRigidbody != null ? other.attachedRigidbody.GetComponent<Racecar>() : null;
        if (car != null && (!this.oneWay || Vector3.Dot(other.attachedRigidbody.linearVelocity, this.transform.forward) > 0))
        {
            switch (this.Type)
            {
                case KeyPointType.Finish:
                    LevelManager.HandleFinish(car.Index);
                    break;

                case KeyPointType.Checkpoint:
                    LevelManager.HandleCheckpoint(car.Index, this.checkpointIndex);
                    break;
            }
        }
    }
}
