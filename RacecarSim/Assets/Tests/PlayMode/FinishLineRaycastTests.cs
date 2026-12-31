using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// A sensor raycast (LIDAR, depth camera) passes through an active autograder finish line.
/// </summary>
public class FinishLineRaycastTests
{
    private GameObject finishLine;

    [TearDown]
    public void DestroyFinishLine()
    {
        Object.Destroy(this.finishLine);
    }

    [UnityTest]
    public IEnumerator SensorRaycast_PassesThroughTheFinishLine()
    {
#if UNITY_EDITOR
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Obstacles/Autograder/AutograderFinishLine.prefab");
        Vector3 origin = new Vector3(9000, 0, 9000);
        this.finishLine = Object.Instantiate(prefab, origin, Quaternion.identity);
        DestinationPoint destination = this.finishLine.GetComponentInChildren<DestinationPoint>(true);
        destination.Enable();
        yield return new WaitForFixedUpdate();
        Physics.SyncTransforms();

        Collider trigger = destination.GetComponent<Collider>();
        Assert.IsTrue(trigger.enabled && trigger.gameObject.activeInHierarchy, "the finish trigger is active, as when it is the current task");
        Vector3 start = trigger.bounds.center - 5 * Vector3.forward;
        bool hit = Physics.Raycast(start, Vector3.forward, out RaycastHit raycastHit, 10, Constants.IgnoreUIMask);
        Assert.IsFalse(hit, hit ? $"the ray hit {raycastHit.collider.name} at {raycastHit.distance:F2}" : "");
#else
        Assert.Ignore("Loads the finish line prefab with AssetDatabase, which needs the editor.");
        yield break;
#endif
    }
}
