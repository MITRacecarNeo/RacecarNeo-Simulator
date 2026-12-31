using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Builds a race course scene, and its autograder scene when the layout lists autograder tasks,
/// from a course layout file: JSON in grid cells with walls, blocks, moving walls, ground lines,
/// stoplights, key points, spawns, and race cameras. Each scene starts as a copy of Demo.unity
/// reduced to its terrain and sun, bakes its own environment lighting once, and is appended to the
/// build list. A rebuild replaces every generated object and keeps the scene files, their lighting,
/// the mesh asset, and the build indices.
/// </summary>
/// <remarks>
/// Pieces join without overlap. A wall run is one mitered mesh. A block face or a moving wall end
/// that meets a wall across it stops at the wall face. A ground line is one mitered strip; a branch
/// line (layer 1) is thinner than the line it meets, so its ends lie under that line.
/// Layout frame: x east, z north, in cells from the south-west corner; headings in degrees
/// clockwise from north. One sim unit is 1 dm.
/// Batch mode:
/// <code>Unity -batchmode -quit -projectPath . -executeMethod CourseBuilder.BuildFromCommandLine -courseLayout PATH</code>
/// </remarks>
public static class CourseBuilder
{
    private const string sourceScenePath = "Assets/Scenes/Demo.unity";
    private const string sourceLightingPath = "Assets/Scenes/DemoSettings.lighting";
    private const string levelManagerPrefabPath = "Assets/Prefabs/LevelManager.prefab";
    private const string autograderLevelManagerPrefabPath = "Assets/Prefabs/LevelManagerAutograder.prefab";
    private const string startPrefabPath = "Assets/Prefabs/KeyPoints/StartPoint.prefab";
    private const string checkpointPrefabPath = "Assets/Prefabs/KeyPoints/Checkpoint.prefab";
    private const string finishPrefabPath = "Assets/Prefabs/KeyPoints/FinishLine.prefab";
    private const string autograderCheckpointPrefabPath = "Assets/Prefabs/Obstacles/Autograder/AutograderCheckpoint.prefab";
    private const string autograderFinishPrefabPath = "Assets/Prefabs/Obstacles/Autograder/AutograderFinishLine.prefab";
    private const string wallMaterialPath = "Assets/Materials/White.mat";
    private const string movingWallMaterialPath = "Assets/Materials/FlatTexture/YellowFlat.mat";
    private static readonly string[] keptPrefabs = { "Assets/Prefabs/Terrain.prefab", "Assets/Prefabs/Sun.prefab" };

    private static readonly Dictionary<string, string> lineMaterialPaths = new Dictionary<string, string>
    {
        { "blue", "Assets/Materials/FlatTexture/BlueFlat.mat" },
        { "green", "Assets/Materials/FlatTexture/GreenFlat.mat" },
        { "red", "Assets/Materials/FlatTexture/RedFlat.mat" },
    };

    private static readonly Dictionary<string, string> signalMaterialPaths = new Dictionary<string, string>
    {
        { "right", "Assets/Materials/FlatTexture/OrangeFlat.mat" },
        { "left", "Assets/Materials/FlatTexture/PurpleFlat.mat" },
        { "straight", "Assets/Materials/Pink.mat" },
        { "stop", "Assets/Materials/FlatTexture/RedFlat.mat" },
    };

    private const float unitsPerMeter = 10;
    private const float epsilon = 1e-3f;
    private const float maxMiter = 3;
    private const float keyPointHeight = 20;

    /// <summary>
    /// Builds the course named by the -courseLayout argument.
    /// </summary>
    public static void BuildFromCommandLine()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-courseLayout");
        if (index < 0 || index + 1 >= args.Length)
        {
            throw new ArgumentException("CourseBuilder: -courseLayout PATH is required");
        }
        CourseBuilder.Build(args[index + 1]);
    }

    /// <summary>
    /// Builds the race scene and, when the layout lists autograder tasks, the autograder scene.
    /// </summary>
    /// <param name="layoutPath">The course layout file.</param>
    public static void Build(string layoutPath)
    {
        Course course = new Course(CarLinkJson.Parse(File.ReadAllText(layoutPath)));
        string racePath = course.Racecar["scene"].AsString();
        string meshPath = $"{Path.GetDirectoryName(racePath).Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(racePath)}Meshes.asset";
        Dictionary<string, Mesh> meshes = CourseBuilder.SaveMeshes(course, meshPath);

        List<string> scenes = new List<string> { racePath };
        CourseBuilder.BuildScene(course, meshes, racePath, false);
        if (course.Layout["autograder"]["tasks"].Count > 0)
        {
            string autograderPath = course.Racecar["autograderScene"].AsString();
            CourseBuilder.BuildScene(course, meshes, autograderPath, true);
            scenes.Add(autograderPath);
        }

        foreach (string scene in scenes)
        {
            if (!EditorBuildSettings.scenes.Any(entry => entry.path == scene))
            {
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Append(new EditorBuildSettingsScene(scene, true)).ToArray();
            }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"CourseBuilder: {course.Layout["name"].AsString()} built ({string.Join(", ", scenes)})");
    }

    #region Scene
    private static void BuildScene(Course course, Dictionary<string, Mesh> meshes, string scenePath, bool autograder)
    {
        string lightingPath = scenePath.Substring(0, scenePath.Length - ".unity".Length) + "Settings.lighting";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
        {
            AssetDatabase.CopyAsset(CourseBuilder.sourceScenePath, scenePath);
        }
        if (AssetDatabase.LoadAssetAtPath<LightingSettings>(lightingPath) == null)
        {
            AssetDatabase.CopyAsset(CourseBuilder.sourceLightingPath, lightingPath);
        }

        UnityEngine.SceneManagement.Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!CourseBuilder.keptPrefabs.Contains(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root)))
            {
                Object.DestroyImmediate(root);
            }
        }
        Terrain terrain = Object.FindAnyObjectByType<Terrain>();
        course.BaseY = terrain != null ? terrain.SampleHeight(Vector3.zero) + terrain.GetPosition().y : 0;

        GameObject keyPoints = new GameObject("KeyPoints");
        GameObject objects = new GameObject("Objects");
        CourseBuilder.AddWalls(course, meshes, CourseBuilder.Child(objects, "Walls"));
        CourseBuilder.AddBlocks(course, CourseBuilder.Child(objects, "Blocks"));
        CourseBuilder.AddMovingWalls(course, CourseBuilder.Child(objects, "Moving Walls"));
        CourseBuilder.AddLines(course, meshes, CourseBuilder.Child(objects, "Lines"));
        CourseBuilder.AddStoplights(course, CourseBuilder.Child(objects, "Stoplights"));

        string managerPath = autograder ? CourseBuilder.autograderLevelManagerPrefabPath : CourseBuilder.levelManagerPrefabPath;
        GameObject levelManager = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(managerPath), scene);
        levelManager.name = "LevelManager";
        CourseBuilder.AddKeyPoints(course, keyPoints, levelManager, autograder);
        CourseBuilder.AddCameras(course, levelManager);

        Lightmapping.lightingSettings = AssetDatabase.LoadAssetAtPath<LightingSettings>(lightingPath);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        // Environment lighting comes from the sky only, so one bake per scene holds across rebuilds
        if (Lightmapping.lightingDataAsset == null || AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset).StartsWith("Assets/Scenes/Demo/"))
        {
            if (!Lightmapping.Bake())
            {
                Debug.LogError($"CourseBuilder: lighting bake failed for {scenePath}");
            }
            EditorSceneManager.SaveScene(scene);
        }
    }

    private static GameObject Child(GameObject parent, string name)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent.transform, false);
        return child;
    }

    private static GameObject Box(GameObject parent, string name, Vector3 center, Vector3 size, float yaw, string materialPath, bool resets)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent.transform, false);
        box.transform.SetPositionAndRotation(center, Quaternion.Euler(0, yaw, 0));
        box.transform.localScale = size;
        box.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (resets)
        {
            box.GetComponent<BoxCollider>().isTrigger = true;
            box.AddComponent<ResetOnCollide>();
        }
        return box;
    }
    #endregion

    #region Course pieces
    private static void AddWalls(Course course, Dictionary<string, Mesh> meshes, GameObject parent)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(CourseBuilder.wallMaterialPath);
        foreach (Course.Run run in course.Walls)
        {
            GameObject wall = CourseBuilder.Child(parent, run.Id);
            wall.transform.position = new Vector3(0, course.BaseY, 0);
            wall.AddComponent<MeshFilter>().sharedMesh = meshes[$"Wall {run.Id}"];
            wall.AddComponent<MeshRenderer>().sharedMaterial = material;

            // One trigger per segment, reaching half a thickness past each joined end so the joins have no gap
            int count = run.Closed ? run.Points.Length : run.Points.Length - 1;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = run.Points[i];
                Vector2 b = run.Points[(i + 1) % run.Points.Length];
                bool joinedA = run.Closed || i > 0;
                bool joinedB = run.Closed || i < count - 1;
                Vector2 direction = (b - a).normalized;
                a -= direction * (joinedA ? course.WallThickness / 2 : 0);
                b += direction * (joinedB ? course.WallThickness / 2 : 0);
                GameObject collider = CourseBuilder.Child(wall, $"Collider {i}");
                collider.transform.SetPositionAndRotation(
                    course.World((a + b) / 2, course.WallHeight / 2),
                    Quaternion.Euler(0, CourseBuilder.Yaw(direction), 0));
                BoxCollider box = collider.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = new Vector3(course.WallThickness, course.WallHeight, (b - a).magnitude);
                collider.AddComponent<ResetOnCollide>();
            }
        }
    }

    private static void AddBlocks(Course course, GameObject parent)
    {
        foreach (CarLinkValue block in course.Layout["blocks"].Items)
        {
            Vector2 min = course.Point(block["min"]);
            Vector2 max = course.Point(block["max"]);
            // A face on a wall line stops at the wall face
            float half = course.WallThickness / 2;
            foreach ((Vector2 a, Vector2 b) in course.WallSegments())
            {
                if (Mathf.Abs(a.x - b.x) < CourseBuilder.epsilon && CourseBuilder.Overlaps(a.y, b.y, min.y, max.y))
                {
                    if (Mathf.Abs(a.x - max.x) < CourseBuilder.epsilon) { max.x -= half; }
                    if (Mathf.Abs(a.x - min.x) < CourseBuilder.epsilon) { min.x += half; }
                }
                if (Mathf.Abs(a.y - b.y) < CourseBuilder.epsilon && CourseBuilder.Overlaps(a.x, b.x, min.x, max.x))
                {
                    if (Mathf.Abs(a.y - max.y) < CourseBuilder.epsilon) { max.y -= half; }
                    if (Mathf.Abs(a.y - min.y) < CourseBuilder.epsilon) { min.y += half; }
                }
            }
            Vector2 size = max - min;
            CourseBuilder.Box(parent, block["id"].AsString(), course.World((min + max) / 2, course.WallHeight / 2),
                new Vector3(size.x, course.WallHeight, size.y), 0, CourseBuilder.wallMaterialPath, true);
        }
    }

    private static void AddMovingWalls(Course course, GameObject parent)
    {
        foreach (CarLinkValue moving in course.Layout["movingWalls"].Items)
        {
            (Vector2 a, Vector2 b) = course.TrimToWalls(course.Point(moving["from"]), course.Point(moving["to"]));
            Vector2 direction = (b - a).normalized;
            GameObject wall = CourseBuilder.Box(parent, moving["id"].AsString(), course.World((a + b) / 2, course.WallHeight / 2),
                new Vector3(course.WallThickness, course.WallHeight, (b - a).magnitude), CourseBuilder.Yaw(direction),
                CourseBuilder.movingWallMaterialPath, true);

            CarLinkValue motion = moving["motion"];
            float hold = motion["hold_s"].AsFloat();
            SerializedObject gate = new SerializedObject(wall.AddComponent<MovingGate>());
            gate.FindProperty("moveDistance").floatValue = course.WallHeight;
            gate.FindProperty("moveSpeed").floatValue = course.WallHeight / motion["move_s"].AsFloat();
            gate.FindProperty("holdTime").floatValue = hold;
            gate.FindProperty("direction").vector3Value = Vector3.up;
            // The cycle opens with a hold in place: hold, lift, hold, lower
            gate.FindProperty("startDelay").floatValue = hold + motion["phase_s"].AsFloat();
            gate.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static void AddLines(Course course, Dictionary<string, Mesh> meshes, GameObject parent)
    {
        foreach (Course.Run line in course.Lines)
        {
            GameObject strip = CourseBuilder.Child(parent, line.Id);
            strip.transform.position = new Vector3(0, course.BaseY, 0);
            strip.AddComponent<MeshFilter>().sharedMesh = meshes[$"Line {line.Id}"];
            strip.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(CourseBuilder.lineMaterialPaths[line.Color]);
        }
    }

    private static void AddStoplights(Course course, GameObject parent)
    {
        float size = course.Meters(course.Racecar["stoplightSize_m"]);
        float bottom = course.Meters(course.Racecar["stoplightBottom_m"]);
        foreach (CarLinkValue light in course.Layout["stoplights"].Items)
        {
            string signal = light["signal"].AsString();
            CourseBuilder.Box(parent, $"Stoplight {signal}", course.World(course.Point(light["cell"]), bottom + size / 2),
                Vector3.one * size, 0, CourseBuilder.signalMaterialPaths[signal], false);
        }
    }

    private static void AddKeyPoints(Course course, GameObject parent, GameObject levelManager, bool autograder)
    {
        CarLinkValue[] spawns = course.Layout["spawns"].Items.OrderBy(spawn => spawn["car"].AsInt()).ToArray();
        Vector3 spawn1 = course.World(course.Point(spawns[0]["at"]), 0);
        Quaternion startRotation = Quaternion.Euler(0, spawns[0]["heading_deg"].AsFloat(), 0);
        Vector3 formation = spawns.Length > 1 ? course.World(course.Point(spawns[1]["at"]), 0) - spawn1 : Vector3.zero;

        SerializedObject manager = new SerializedObject(levelManager.GetComponent<LevelManager>());
        SerializedProperty offsets = manager.FindProperty("twoCarSpawnOffsets");
        offsets.arraySize = 2;
        offsets.GetArrayElementAtIndex(0).vector3Value = Vector3.zero;
        offsets.GetArrayElementAtIndex(1).vector3Value = formation;
        manager.ApplyModifiedPropertiesWithoutUndo();

        Dictionary<(string, int), (Vector3 Center, Quaternion Rotation, float Width, bool OneWay)> lines =
            new Dictionary<(string, int), (Vector3, Quaternion, float, bool)>();
        foreach (CarLinkValue key in course.Layout["keyPoints"].Items)
        {
            string type = key["type"].AsString();
            int index = key["index"].AsInt();
            Quaternion rotation = Quaternion.Euler(0, key["heading_deg"].AsFloat(), 0);
            if (type == "start")
            {
                GameObject start = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CourseBuilder.startPrefabPath), parent.scene);
                start.transform.SetParent(parent.transform, false);
                start.transform.SetPositionAndRotation(course.World(course.Point(key["at"]), 0), rotation);
                continue;
            }

            (Vector2 a, Vector2 b) = course.TrimToWalls(course.Point(key["from"]), course.Point(key["to"]));
            Vector3 center = course.World((a + b) / 2, 0);
            float width = (b - a).magnitude;
            // A one-way line counts only when crossed along its heading
            bool oneWay = !key["oneWay"].IsNull && key["oneWay"].AsBool();
            lines[(type, index)] = (center, rotation, width, oneWay);

            // The key point is also the reset pose: shift it so the two-car formation is centered on the line
            Vector3 formationLocal = Quaternion.Inverse(startRotation) * formation;
            Vector3 position = center - rotation * formationLocal / 2;
            int keyType = type == "checkpoint" ? (int)KeyPoint.KeyPointType.Checkpoint : (int)KeyPoint.KeyPointType.Finish;
            GameObject keyPoint;
            if (autograder)
            {
                // Resets only; the autograder tasks draw the lines
                // Ignore Raycast, as the key point prefabs: the LIDAR and depth rays hit triggers
                keyPoint = new GameObject($"{type} {index}") { layer = LayerMask.NameToLayer("Ignore Raycast") };
                keyPoint.AddComponent<BoxCollider>().isTrigger = true;
                keyPoint.AddComponent<KeyPoint>();
            }
            else
            {
                string prefab = type == "checkpoint" ? CourseBuilder.checkpointPrefabPath : CourseBuilder.finishPrefabPath;
                keyPoint = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), parent.scene);
            }
            keyPoint.transform.SetParent(parent.transform, false);
            keyPoint.transform.SetPositionAndRotation(position, rotation);
            SerializedObject serialized = new SerializedObject(keyPoint.GetComponent<KeyPoint>());
            serialized.FindProperty("type").enumValueIndex = keyType;
            serialized.FindProperty("checkpointIndex").intValue = index;
            serialized.FindProperty("oneWay").boolValue = oneWay;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            CourseBuilder.FitLine(keyPoint, Quaternion.Inverse(rotation) * (center - position), width);
        }

        if (!autograder)
        {
            return;
        }
        AutograderManager autograderManager = levelManager.GetComponentInChildren<AutograderManager>();
        foreach (CarLinkValue task in course.Layout["autograder"]["tasks"].Items)
        {
            string type = task["keyPoint"].AsString();
            (Vector3 center, Quaternion rotation, float width, bool oneWay) = lines[(type, task["index"].AsInt())];
            string prefab = type == "checkpoint" ? CourseBuilder.autograderCheckpointPrefabPath : CourseBuilder.autograderFinishPrefabPath;
            GameObject line = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), parent.scene);
            line.transform.SetParent(autograderManager.transform, false);
            line.transform.SetPositionAndRotation(center, rotation);
            CourseBuilder.FitLine(line, Vector3.zero, width);
            SerializedObject destination = new SerializedObject(line.GetComponentInChildren<DestinationPoint>());
            destination.FindProperty("points").floatValue = task["points"].AsFloat();
            destination.FindProperty("oneWay").boolValue = oneWay;
            destination.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    /// <summary>
    /// Sizes a key point or autograder line's trigger and ground stripe to a width, centered at a local offset.
    /// </summary>
    private static void FitLine(GameObject line, Vector3 localCenter, float width)
    {
        BoxCollider box = line.GetComponentInChildren<BoxCollider>();
        box.center = new Vector3(localCenter.x, CourseBuilder.keyPointHeight / 2, localCenter.z);
        box.size = new Vector3(width, CourseBuilder.keyPointHeight, 1);
        Transform plane = line.transform.Find("Plane");
        if (plane != null)
        {
            // The Plane mesh is 10 units square
            plane.localPosition = new Vector3(localCenter.x, plane.localPosition.y, localCenter.z);
            plane.localScale = new Vector3(width / 10, plane.localScale.y, plane.localScale.z);
        }
    }

    private static void AddCameras(Course course, GameObject levelManager)
    {
        foreach (CarLinkValue entry in course.Layout["cameras"].Items)
        {
            GameObject cameraObject = CourseBuilder.Child(levelManager, entry["name"].AsString());
            cameraObject.transform.SetPositionAndRotation(
                course.World(course.Point(entry["at"]), entry["height_cells"].AsFloat() * course.Unit),
                Quaternion.Euler(entry["pitch_deg"].AsFloat(), entry["yaw_deg"].AsFloat(), 0));
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = entry["fov_deg"].AsFloat();
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 1000;
            // LevelManager enables the selected race camera and sets its target texture in a race
            camera.enabled = false;
        }
    }
    #endregion

    #region Meshes
    private static Dictionary<string, Mesh> SaveMeshes(Course course, string path)
    {
        List<Mesh> built = new List<Mesh>();
        foreach (Course.Run wall in course.Walls)
        {
            built.Add(CourseBuilder.Strip($"Wall {wall.Id}", wall.Points, wall.Closed, course.WallThickness, course.WallHeight));
        }
        foreach (Course.Run line in course.Lines)
        {
            float thickness = course.LineThickness - line.Layer * course.LineLayerStep;
            built.Add(CourseBuilder.Strip($"Line {line.Id}", line.Points, line.Closed, course.LineWidth, thickness));
        }

        // The main asset is an empty mesh named after the file (Unity renames the main object to it);
        // the course meshes are sub-assets, updated in place so their IDs stay stable across rebuilds
        Object main = AssetDatabase.LoadMainAssetAtPath(path);
        if (main == null)
        {
            main = new Mesh();
            AssetDatabase.CreateAsset(main, path);
        }
        ((Mesh)main).Clear();
        Dictionary<string, Mesh> existing = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<Mesh>()
            .Where(mesh => mesh != main)
            .ToDictionary(mesh => mesh.name);
        Dictionary<string, Mesh> saved = new Dictionary<string, Mesh>();
        foreach (Mesh mesh in built)
        {
            if (existing.TryGetValue(mesh.name, out Mesh target))
            {
                target.Clear();
                target.SetVertices(mesh.vertices);
                target.SetNormals(mesh.normals);
                target.SetUVs(0, mesh.uv);
                target.SetTriangles(mesh.triangles, 0);
                target.RecalculateBounds();
                existing.Remove(mesh.name);
                saved[mesh.name] = target;
            }
            else
            {
                AssetDatabase.AddObjectToAsset(mesh, path);
                saved[mesh.name] = mesh;
            }
        }
        foreach (Mesh stale in existing.Values)
        {
            Object.DestroyImmediate(stale, true);
        }
        AssetDatabase.SaveAssets();
        return saved;
    }

    /// <summary>
    /// A flat-topped strip of a width and height along a polyline in the XZ plane, from y = 0 up:
    /// mitered at every bend, flat ends when open, no bottom face.
    /// </summary>
    private static Mesh Strip(string name, Vector2[] points, bool closed, float width, float height)
    {
        int n = points.Length;
        Vector2[] left = new Vector2[n];
        Vector2[] right = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            bool hasIn = closed || i > 0;
            bool hasOut = closed || i < n - 1;
            Vector2 normalIn = hasIn ? CourseBuilder.Left(points[i] - points[(i - 1 + n) % n]) : Vector2.zero;
            Vector2 normalOut = hasOut ? CourseBuilder.Left(points[(i + 1) % n] - points[i]) : Vector2.zero;
            Vector2 miter = (normalIn + normalOut).normalized;
            float scale = Mathf.Min(1 / Vector2.Dot(miter, hasOut ? normalOut : normalIn), CourseBuilder.maxMiter);
            left[i] = points[i] + miter * scale * width / 2;
            right[i] = points[i] - miter * scale * width / 2;
        }

        List<Vector3> vertices = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<int> triangles = new List<int>();
        Vector3 At(Vector2 p, float y) => new Vector3(p.x, y, p.y);
        int segments = closed ? n : n - 1;
        for (int i = 0; i < segments; i++)
        {
            int j = (i + 1) % n;
            Vector2 outward = CourseBuilder.Left(points[j] - points[i]);
            CourseBuilder.Quad(vertices, normals, triangles, At(left[i], height), At(left[j], height), At(right[j], height), At(right[i], height), Vector3.up);
            CourseBuilder.Quad(vertices, normals, triangles, At(left[i], 0), At(left[j], 0), At(left[j], height), At(left[i], height), At(outward, 0));
            CourseBuilder.Quad(vertices, normals, triangles, At(right[i], 0), At(right[j], 0), At(right[j], height), At(right[i], height), At(-outward, 0));
        }
        if (!closed)
        {
            Vector2 back = (points[0] - points[1]).normalized;
            Vector2 front = (points[n - 1] - points[n - 2]).normalized;
            CourseBuilder.Quad(vertices, normals, triangles, At(left[0], 0), At(right[0], 0), At(right[0], height), At(left[0], height), At(back, 0));
            CourseBuilder.Quad(vertices, normals, triangles, At(left[n - 1], 0), At(right[n - 1], 0), At(right[n - 1], height), At(left[n - 1], height), At(front, 0));
        }

        Mesh mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, Enumerable.Repeat(new Vector2(0.5f, 0.5f), vertices.Count).ToList());
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Adds a flat quad facing outward: two triangles wound so their front faces point along outward.
    /// </summary>
    private static void Quad(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
    {
        int first = vertices.Count;
        vertices.AddRange(new[] { a, b, c, d });
        normals.AddRange(Enumerable.Repeat(outward.normalized, 4));
        bool forward = Vector3.Dot(Vector3.Cross(b - a, c - a), outward) > 0;
        triangles.AddRange(forward
            ? new[] { first, first + 1, first + 2, first, first + 2, first + 3 }
            : new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
    }

    /// <summary>
    /// The unit normal to the left of a direction in the XZ plane (x east, y north).
    /// </summary>
    private static Vector2 Left(Vector2 direction)
    {
        Vector2 d = direction.normalized;
        return new Vector2(-d.y, d.x);
    }

    private static float Yaw(Vector2 direction)
    {
        return Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
    }

    private static bool Overlaps(float a0, float a1, float b0, float b1)
    {
        return Mathf.Min(Mathf.Max(a0, a1), b1) - Mathf.Max(Mathf.Min(a0, a1), b0) > CourseBuilder.epsilon;
    }
    #endregion

    /// <summary>
    /// A parsed course layout with sizes in sim units and points in world XZ, centered on the origin.
    /// </summary>
    private sealed class Course
    {
        public sealed class Run
        {
            public string Id;
            public Vector2[] Points;
            public bool Closed;
            public string Color;
            public int Layer;
        }

        public readonly CarLinkValue Layout;
        public readonly CarLinkValue Racecar;
        public readonly float Unit;
        public readonly Vector2 Size;
        public readonly float WallHeight;
        public readonly float WallThickness;
        public readonly float LineWidth;
        public readonly float LineThickness;
        public readonly float LineLayerStep;
        public readonly Run[] Walls;
        public readonly Run[] Lines;
        public float BaseY;

        public Course(CarLinkValue layout)
        {
            this.Layout = layout;
            this.Racecar = layout["racecar"];
            this.Unit = layout["cell_m"].AsFloat() * CourseBuilder.unitsPerMeter;
            this.Size = new Vector2(layout["size_cells"][0].AsFloat(), layout["size_cells"][1].AsFloat());
            this.WallHeight = this.Meters(this.Racecar["wallHeight_m"]);
            this.WallThickness = this.Meters(this.Racecar["wallThickness_m"]);
            this.LineWidth = this.Meters(this.Racecar["lineWidth_m"]);
            this.LineThickness = this.Meters(this.Racecar["lineThickness_m"]);
            this.LineLayerStep = this.Meters(this.Racecar["lineLayerStep_m"]);
            this.Walls = layout["walls"].Items.Select(this.ReadRun).ToArray();
            this.Lines = layout["lines"].Items.Select(this.ReadRun).ToArray();
        }

        public float Meters(CarLinkValue value)
        {
            return value.AsFloat() * CourseBuilder.unitsPerMeter;
        }

        /// <summary>
        /// A layout cell point in world XZ units.
        /// </summary>
        public Vector2 Point(CarLinkValue cell)
        {
            return (new Vector2(cell[0].AsFloat(), cell[1].AsFloat()) - this.Size / 2) * this.Unit;
        }

        public Vector3 World(Vector2 point, float height)
        {
            return new Vector3(point.x, this.BaseY + height, point.y);
        }

        public IEnumerable<(Vector2 A, Vector2 B)> WallSegments()
        {
            foreach (Run run in this.Walls)
            {
                int count = run.Closed ? run.Points.Length : run.Points.Length - 1;
                for (int i = 0; i < count; i++)
                {
                    yield return (run.Points[i], run.Points[(i + 1) % run.Points.Length]);
                }
            }
        }

        /// <summary>
        /// Shortens a segment by half a wall thickness at each end that meets a wall line across it.
        /// An end that continues a wall in line (a gap filler) is kept.
        /// </summary>
        public (Vector2, Vector2) TrimToWalls(Vector2 a, Vector2 b)
        {
            Vector2 direction = (b - a).normalized;
            Vector2 trimmedA = a;
            Vector2 trimmedB = b;
            foreach ((Vector2 p, Vector2 q) in this.WallSegments())
            {
                Vector2 wall = (q - p).normalized;
                if (Mathf.Abs(Vector2.Dot(wall, direction)) > 1 - CourseBuilder.epsilon)
                {
                    continue;
                }
                if (Course.OnSegment(a, p, q))
                {
                    trimmedA = a + direction * this.WallThickness / 2;
                }
                if (Course.OnSegment(b, p, q))
                {
                    trimmedB = b - direction * this.WallThickness / 2;
                }
            }
            return (trimmedA, trimmedB);
        }

        private static bool OnSegment(Vector2 point, Vector2 p, Vector2 q)
        {
            Vector2 closest = p + Vector2.Dot(point - p, q - p) / (q - p).sqrMagnitude * (q - p);
            float t = Vector2.Dot(closest - p, q - p) / (q - p).sqrMagnitude;
            return (closest - point).magnitude < CourseBuilder.epsilon && t > -CourseBuilder.epsilon && t < 1 + CourseBuilder.epsilon;
        }

        private Run ReadRun(CarLinkValue value)
        {
            return new Run
            {
                Id = value["id"].AsString(),
                Points = value["points"].Items.Select(this.Point).ToArray(),
                Closed = !value["closed"].IsNull && value["closed"].AsBool(),
                Color = value["color"].IsNull ? null : value["color"].AsString(),
                Layer = value["layer"].IsNull ? 0 : value["layer"].AsInt(),
            };
        }
    }
}
