using UnityEngine;

/// <summary>
/// An autograder task in which the user must drive to a specific point.
/// </summary>
public class DestinationPoint : AutograderTask
{
    #region Set in Unity Editor
    /// <summary>
    /// When true, the task completes only while the car moves along this object's forward
    /// direction, so a line crossed backward does not count.
    /// </summary>
    [SerializeField]
    private bool oneWay = false;
    #endregion

    private void OnTriggerEnter(Collider other)
    {
        Racecar racecar = other.GetComponentInParent<Racecar>();
        if (racecar != null && (!this.oneWay || (other.attachedRigidbody != null && Vector3.Dot(other.attachedRigidbody.linearVelocity, this.transform.forward) > 0)))
        {
            AutograderManager.CompleteTask(this);
        }
    }
}