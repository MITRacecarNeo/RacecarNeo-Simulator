using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Autograder destination triggers are invisible markers: the LIDAR and depth camera must not see
/// them (their raycasts use Constants.IgnoreUIMask and hit triggers), but the car must still enter
/// them so the task completes.
/// </summary>
public class AutograderTriggerLayerTests
{
    private const string autograderPrefabFolder = "Assets/Prefabs/Obstacles/Autograder";

    public static IEnumerable<string> AutograderPrefabs()
    {
        return AssetDatabase.FindAssets("t:Prefab", new[] { AutograderTriggerLayerTests.autograderPrefabFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .OrderBy(path => path);
    }

    [Test]
    public void FinishLinePrefab_IsChecked()
    {
        CollectionAssert.Contains(AutograderTriggerLayerTests.AutograderPrefabs().ToList(), AutograderTriggerLayerTests.autograderPrefabFolder + "/AutograderFinishLine.prefab");
    }

    [TestCaseSource(nameof(AutograderPrefabs))]
    public void DestinationPointTriggers_AreHiddenFromSensorsButReachableByTheCar(string prefabPath)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        int[] carLayers = AutograderTriggerLayerTests.CarColliderLayers();
        Assert.IsNotEmpty(carLayers, "the Racecar prefab has solid colliders");

        foreach (DestinationPoint destination in prefab.GetComponentsInChildren<DestinationPoint>(true))
        {
            foreach (Collider trigger in destination.GetComponents<Collider>().Where(collider => collider.isTrigger))
            {
                int layer = trigger.gameObject.layer;
                string name = $"{prefabPath}: {trigger.gameObject.name} ({trigger.GetType().Name}, layer {layer} {LayerMask.LayerToName(layer)})";
                Assert.AreEqual(0, Constants.IgnoreUIMask & (1 << layer), $"{name} is hit by the LIDAR and depth raycasts");
                foreach (int carLayer in carLayers)
                {
                    Assert.IsFalse(Physics.GetIgnoreLayerCollision(layer, carLayer), $"{name} does not collide with the car's layer {carLayer}, so the task never completes");
                }
            }
        }
    }

    /// <summary>
    /// Time-trial scenes whose slalom penalty zones (invisible SlalomCone triggers) are scene objects.
    /// </summary>
    public static readonly string[] SlalomPenaltyScenes =
    {
        "Assets/Scenes/Community/Greece_FinalAutograder/FinalAutograder_TimeTrial2025.unity",
        "Assets/Scenes/Community/Greece_FinalAutograder/FinalAutograder_TimeTrial2026.unity",
        "Assets/Scenes/Community/Greece_Final_TimeTrial2025.unity",
        "Assets/Scenes/Community/Greece_Final_TimeTrial2026.unity",
    };

    [TestCaseSource(nameof(SlalomPenaltyScenes))]
    public void SlalomPenaltyZones_AreHiddenFromSensorsButReachableByTheCar(string scenePath)
    {
        int[] carLayers = AutograderTriggerLayerTests.CarColliderLayers();
        UnityEngine.SceneManagement.Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        try
        {
            SlalomCone[] zones = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<SlalomCone>(true)).ToArray();
            Assert.IsNotEmpty(zones, "the scene has slalom penalty zones");
            foreach (SlalomCone zone in zones)
            {
                foreach (Collider trigger in zone.GetComponents<Collider>().Where(collider => collider.isTrigger && zone.GetComponentsInChildren<Renderer>(true).Length == 0))
                {
                    int layer = trigger.gameObject.layer;
                    string name = $"{scenePath}: {zone.transform.parent?.name}/{zone.name} (layer {layer} {LayerMask.LayerToName(layer)})";
                    Assert.AreEqual(0, Constants.IgnoreUIMask & (1 << layer), $"{name} is hit by the LIDAR and depth raycasts");
                    foreach (int carLayer in carLayers)
                    {
                        Assert.IsFalse(Physics.GetIgnoreLayerCollision(layer, carLayer), $"{name} does not collide with the car's layer {carLayer}");
                    }
                }
            }
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>
    /// Autograder scenes whose key point triggers are scene objects (CourseBuilder).
    /// </summary>
    public static readonly string[] KeyPointScenes =
    {
        "Assets/Scenes/GrandPrixFiles/MGP/MGP2026Fa_Autograder.unity",
    };

    [TestCaseSource(nameof(KeyPointScenes))]
    public void KeyPointTriggers_AreHiddenFromSensorsButReachableByTheCar(string scenePath)
    {
        int[] carLayers = AutograderTriggerLayerTests.CarColliderLayers();
        UnityEngine.SceneManagement.Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        try
        {
            KeyPoint[] keyPoints = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<KeyPoint>(true)).ToArray();
            Assert.IsNotEmpty(keyPoints, "the scene has key points");
            foreach (KeyPoint keyPoint in keyPoints)
            {
                foreach (Collider trigger in keyPoint.GetComponents<Collider>().Where(collider => collider.isTrigger))
                {
                    int layer = trigger.gameObject.layer;
                    string name = $"{scenePath}: {keyPoint.name} (layer {layer} {LayerMask.LayerToName(layer)})";
                    Assert.AreEqual(0, Constants.IgnoreUIMask & (1 << layer), $"{name} is hit by the LIDAR and depth raycasts");
                    foreach (int carLayer in carLayers)
                    {
                        Assert.IsFalse(Physics.GetIgnoreLayerCollision(layer, carLayer), $"{name} does not collide with the car's layer {carLayer}");
                    }
                }
            }
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static int[] CarColliderLayers()
    {
        GameObject car = AssetDatabase.LoadAssetAtPath<GameObject>(RacecarPrefabSetup.PrefabPath);
        return car.GetComponentsInChildren<Collider>(true).Where(collider => !collider.isTrigger).Select(collider => collider.gameObject.layer).Distinct().ToArray();
    }
}
