using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The possible modes of the simulation.
/// </summary>
public enum SimulationMode
{
    DefaultDrive,
    UserProgram,
    Wait,
    Finished
}

/// <summary>
/// The possible modes in which a level can be run.
/// </summary>
public enum LevelManagerMode
{
    Exploration,
    Autograder,
    Race
}

/// <summary>
/// The top level controller managing a simulation level.
/// </summary>
public class LevelManager : MonoBehaviour
{
    #region Set in Unity Editor
    /// <summary>
    /// The prefab which is copied to spawn players.
    /// </summary>
    [SerializeField]
    private GameObject playerPrefab;

    /// <summary>
    /// The prefab which is copied to create the Heads Up Display (HUD).
    /// </summary>
    [SerializeField]
    private GameObject hudPrefab;

    /// <summary>
    /// The prefab which is copied to create the screen manager for a race with multiple cars.
    /// </summary>
    [SerializeField]
    private GameObject raceScreenPrefab;

    /// <summary>
    /// The default start key point, with a position and rotation of zero.
    /// </summary>
    [SerializeField]
    private GameObject defaultStart;

    // The Unity Editor does not support jagged arrays,
    // so we resort to hard coding settable positions for up to four cars.

    /// <summary>
    /// The offsets from which two cars will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] twoCarSpawnOffsets = { new Vector3(-4, 0, 0), new Vector3(4, 0, 0) };

    /// <summary>
    /// The offsets from which three cars will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] threeCarSpawnOffsets = { new Vector3(-5, 0, 0), new Vector3(0, 0, 0), new Vector3(5, 0, 0) };

    /// <summary>
    /// The offsets from which two cars will be spawned from the start point.
    /// </summary>
    [SerializeField]
    private Vector3[] fourCarSpawnOffsets = { new Vector3(-4, 0, 0), new Vector3(4, 0, 0), new Vector3(-4, 0, -8), new Vector3(4, 0, -8) };
    #endregion

    #region Constants
    /// <summary>
    /// The width and height of a race camera view texture.
    /// </summary>
    private static readonly int[] raceScreenTextureDimensions = { 960, 600 };

    /// <summary>
    /// The minimum time scale at which the simulation can run.
    /// </summary>
    private const float minTimeScale = 1.0f / 64.0f;
    #endregion

    #region Public Interface
    /// <summary>
    /// The number of players (racecars) in the level.
    /// </summary>
    public static int NumPlayers = 1;

    /// <summary>
    /// True if the current simulation is an evaluation run.
    /// </summary>
    public static LevelManagerMode LevelManagerMode;

    /// <summary>
    /// The info of the current level.
    /// </summary>
    public static LevelInfo LevelInfo = LevelInfo.DefaultLevel;

    /// <summary>
    /// The total time penalty in seconds added to the level.
    /// </summary>
    public static float TimePenalty { get { return LevelManager.instance.timePenalty; } }

    /// <summary>
    /// The current simulation mode, or Wait if no level is loaded.
    /// </summary>
    public static SimulationMode Mode { get { return LevelManager.instance != null ? LevelManager.instance.simulationMode : SimulationMode.Wait; } }

    /// <summary>
    /// The key point a car most recently passed: 0 for the start, i + 1 for checkpoint i, and
    /// the checkpoint count + 1 for the finish.
    /// </summary>
    /// <param name="carIndex">The index of the car.</param>
    public static int GetKeyPointIndex(int carIndex)
    {
        return LevelManager.instance.curKeyPoints[carIndex];
    }

    /// <summary>
    /// Displays a simulation error to the screen manager and logs it to standard error.
    /// </summary>
    /// <param name="errorText">A message describing the error.</param>
    public static void HandleError(string errorText)
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            LevelManager.instance.autograderManager?.HandleError();
            LevelManager.FinishAutograder();
        }
        else
        {
            LevelManager.instance.simulationMode = LevelManager.LevelManagerMode == LevelManagerMode.Exploration ? SimulationMode.DefaultDrive : SimulationMode.Wait;
            LevelManager.instance.screenManager.UpdateMode(LevelManager.instance.simulationMode);

            errorText = $">> Error: {errorText} Returning to {LevelManager.instance.simulationMode} mode.";
            LevelManager.instance.screenManager.ShowError(errorText);
        }

        Debug.LogError(errorText);
    }

    /// <summary>
    /// Show a text message to the user on the screen.
    /// </summary>
    /// <param name="message">The text to show.</param>
    /// <param name="color">The color of the text.</param>
    /// <param name="persistTime">The time in seconds the text is shown.</param>
    public static void ShowMessage(string text, Color color, float persistTime)
    {
        if (LevelManager.instance == null)
        {
            return;
        }
        LevelManager.instance.screenManager.ShowMessage(text, color, persistTime);
    }

    /// <summary>
    /// Handles when a car passes a checkpoint.
    /// </summary>
    /// <param name="carIndex">The index of the car which passed the checkpoint.</param>
    /// <param name="checkpointIndex">The index of the checkpoint which was passed.</param>
    public static void HandleCheckpoint(int carIndex, int checkpointIndex)
    {
        // Only count the checkpoint if it is the next one for this car; checkpoints must be passed in order.
        // Key point index = checkpoint index + 1 (the start is key point 0), so the car must be at key point checkpointIndex.
        if (!LevelManager.instance.failed && LevelManager.instance.curKeyPoints[carIndex] == checkpointIndex)
        {
            // Add 1 to account for the start, making this a key point index
            checkpointIndex++;
            LevelManager.instance.curKeyPoints[carIndex] = checkpointIndex;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Race && carIndex == 0)
            {
                LevelManager.instance.keyPointDurations[checkpointIndex] = LevelManager.instance.CurTime - LevelManager.instance.prevKeyPointTime;
                LevelManager.instance.prevKeyPointTime = LevelManager.instance.CurTime;
            }
        }
    }

    /// <summary>
    /// Handles when a car passes the finish line.
    /// </summary>
    /// <param name="carIndex">The index of the car which passed the finish line.</param>
    public static void HandleFinish(int carIndex)
    {
        int finishIndex = LevelManager.instance.keyPoints.Length - 1;

        // Only count if the car passed every checkpoint and has not finished yet
        if (!LevelManager.instance.failed && LevelManager.instance.curKeyPoints[carIndex] == finishIndex - 1)
        {
            LevelManager.instance.curKeyPoints[carIndex] = finishIndex;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                if (carIndex == 0)
                {
                    LevelManager.instance.keyPointDurations[finishIndex] = LevelManager.instance.CurTime - LevelManager.instance.prevKeyPointTime;
                    LevelManager.instance.totalDuration = LevelManager.instance.CurTime;
                }

                // Trigger a win when all cars have finished
                if (LevelManager.instance.curKeyPoints.All(x => x == finishIndex))
                {
                    bool isNewBestTime =
                        LevelManager.NumPlayers == 1 &&
                        SavedDataManager.Data.GetBestTimes(LevelManager.LevelInfo).OverallTime > LevelManager.instance.CurTime;

                    LevelManager.instance.simulationMode = SimulationMode.Finished;

                    // Programs are no longer updated once the race is finished; without a stop, each car
                    // keeps driving on its last command
                    foreach (Racecar player in LevelManager.instance.players)
                    {
                        player.Drive.Stop();
                    }

                    LevelManager.instance.screenManager.HandleWin(LevelManager.instance.CurTime, isNewBestTime);
                    LevelManager.instance.screenManager.UpdateTime(LevelManager.instance.CurTime, LevelManager.instance.keyPointDurations);
                    LevelManager.instance.screenManager.UpdateMode(LevelManager.instance.simulationMode);
                }
            }
        }
    }

    /// <summary>
    /// Handles when a car fails the objective.
    /// </summary>
    /// <param name="carIndex">The car which failed.</param>
    /// <param name="failureMessage">The message to display describing the reason the objective was failed.</param>
    public static void HandleFailure(int carIndex, string failureMessage)
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            LevelManager.instance.autograderManager.HandleFailure();
        }

        // Do not count the failure if the car has already finished
        else if (!(LevelManager.LevelManagerMode == LevelManagerMode.Race && LevelManager.instance.curKeyPoints[carIndex] == LevelManager.instance.keyPoints.Length - 1))
        {
            LevelManager.instance.screenManager.HandleFailure(carIndex, failureMessage);

            if (LevelManager.NumPlayers > 1)
            {
                LevelManager.ResetCar(carIndex);
            }
            else if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                LevelManager.instance.failed = true;
            }
        }
    }

    /// <summary>
    /// Adds a time penalty for the entire race.
    /// </summary>
    /// <param name="penalty">The time penalty in seconds.</param>
    /// <remarks>If there are multiple cars in the race, this will penalize all cars.</remarks>
    public static void AddTimePenalty(float penalty)
    {
        // Exploration has no clock, so the penalty is only shown there
        if (LevelManager.LevelManagerMode != LevelManagerMode.Exploration)
        {
            LevelManager.instance.timePenalty += penalty;
        }
        LevelManager.instance.screenManager.ShowWarning($"Time penalty: +{penalty:F1} seconds");
    }

    /// <summary>
    /// Reset a car to its last checkpoint.
    /// </summary>
    /// <param name="carIndex">The index of the car to reset.</param>
    public static void ResetCar(int carIndex)
    {
        (Vector3 position, Quaternion rotation) = LevelManager.instance.GetResetPose(carIndex);

        // Stop physics first
        Rigidbody carRigidBody = LevelManager.instance.players[carIndex].GetComponent<Rigidbody>();
        carRigidBody.linearVelocity = Vector3.zero;
        carRigidBody.angularVelocity = Vector3.zero;

        // Use physics-aware movement methods
        carRigidBody.MovePosition(position);
        carRigidBody.MoveRotation(rotation);

        // Backup direct transform setting
        LevelManager.instance.players[carIndex].transform.position = position;
        LevelManager.instance.players[carIndex].transform.rotation = rotation;
    }

    /// <summary>
    /// Reduce the speed of the car to half.
    /// </summary>
    /// <param name="carIndex"> The index of the car to slow down.</param>
    public static void SlowDown(int carIndex, float maxSpeed)
    {
        // Slow the speed of the car if its above the specified limit
        Rigidbody carRigidBody = LevelManager.instance.players[carIndex].GetComponent<Rigidbody>();
        if (carRigidBody.linearVelocity.magnitude > maxSpeed) 
        {
            carRigidBody.linearVelocity = carRigidBody.linearVelocity * 0.5f;
        }
    }

    /// <summary>
    /// Notifies the LevelManager that number of connected Python script(s) have changed.
    /// </summary>
    public static void UpdateConnectedPrograms()
    {
        // Applied in the next call to Update, after the Python interface finishes the current frame
        if (LevelManager.instance != null)
        {
            LevelManager.instance.wasConnectedProgramsChanged = true;
        }
    }

    /// <summary>
    /// Returns a racecar in the current level.
    /// </summary>
    /// <param name="index">The index of the racecar to return.</param>
    /// <returns>The racecar with the specified index, or null if no level is loaded or the index is out of range.</returns>
    public static Racecar GetCar(int index = 0)
    {
        LevelManager current = LevelManager.instance;
        if (current == null || current.players == null || index < 0 || index >= current.players.Length)
        {
            return null;
        }
        return current.players[index];
    }

    /// <summary>
    /// World positions of the level's key points in race order (start, checkpoints, finish), for
    /// the HUD map; empty without a level.
    /// </summary>
    public static Vector3[] KeyPointPositions
    {
        get
        {
            KeyPoint[] points = LevelManager.instance?.keyPoints;
            return points == null ? new Vector3[0] : points.Select(point => point.transform.position).ToArray();
        }
    }

    /// <summary>
    /// Index in KeyPointPositions of the key point a car is heading for, or -1 after the finish.
    /// </summary>
    public static int NextKeyPoint(int carIndex = 0)
    {
        LevelManager current = LevelManager.instance;
        if (current?.curKeyPoints == null || carIndex < 0 || carIndex >= current.curKeyPoints.Length)
        {
            return -1;
        }
        int next = current.curKeyPoints[carIndex] + 1;
        return next < current.keyPoints.Length ? next : -1;
    }
    /// <summary>
    /// Restarts the current level, as START + BACK does.
    /// </summary>
    public static void RestartLevel()
    {
        LevelManager.instance?.HandleRestart();
    }

    /// <summary>
    /// Move to the next autograder level.
    /// </summary>
    public static void NextAutograderLevel()
    {
        if (LevelManager.LevelManagerMode != LevelManagerMode.Autograder)
        {
            Debug.LogError("[NextAutograderLevel]: this method should only be called in when the LevelManager is in Autograder mode.");
            return;
        }

        LevelManager.cachedPythonInterface = LevelManager.instance.pythonInterface;
        LevelManager.instance.isPythonInterfaceHandedOff = true;
        LevelManager.autograderBuildIndex++;

        // The Python program stays connected; it waits for the next update while the level is frozen
        float timeScale = Time.timeScale;
        int buildIndex = LevelManager.autograderBuildIndex;
        LevelManager.instance.LeaveLevel(beforeLoad => SceneFlow.Load(buildIndex, SceneTransition.Wipe, beforeLoad, AutograderManager.TrialResultSeconds), timeScale);

    }

    /// <summary>
    /// Finish the autograder for the current lab and display the autograder summary.
    /// </summary>
    public static void FinishAutograder()
    {
        LevelManager.instance.SetTimeScale(1.0f);
        LevelManager.instance.pythonInterface.HandleExit();
        LevelManager.cachedPythonInterface = null;
        LevelManager.instance.LeaveLevel(beforeLoad => SceneFlow.Load(AutograderManager.AutograderSummaryScene, SceneTransition.Wipe, beforeLoad, AutograderManager.TrialResultSeconds), 1);
    }
    #endregion

    /// <summary>
    /// A static reference to the current LevelManager (there is only ever one at a time).
    /// </summary>
    private static LevelManager instance;

    /// <summary>
    /// A reference to the python interface carried over from the previous level.
    /// </summary>
    private static PythonInterface cachedPythonInterface = null;

    /// <summary>
    /// Render textures created for race views, released when the level unloads.
    /// </summary>
    private readonly List<RenderTexture> ownedRenderTextures = new List<RenderTexture>();

    /// <summary>
    /// The build index of the current autograder level.
    /// </summary>
    private static int autograderBuildIndex;

    /// <summary>
    /// Encapsulates the interaction with Python scripts.
    /// </summary>
    private PythonInterface pythonInterface;

    /// <summary>
    /// True once the Python interface was passed to the next autograder level, which then owns it.
    /// </summary>
    private bool isPythonInterfaceHandedOff;

    /// <summary>
    /// The autograder manager for the current level, if relevant.
    /// </summary>
    private AutograderManager autograderManager;

    /// <summary>
    /// The object managing the 2D screen content.
    /// </summary>
    private ScreenManager screenManager;

    /// <summary>
    /// The racecars in the current simulation.
    /// </summary>
    private Racecar[] players;

    /// <summary>
    /// The current simulation mode.
    /// </summary>
    private SimulationMode simulationMode;

    /// <summary>
    /// The key points in the current level.
    /// </summary>
    private KeyPoint[] keyPoints;

    /// <summary>
    /// The most recent key point which each car passed.
    /// </summary>
    private int[] curKeyPoints;

    /// <summary>
    /// True if the level has been failed.
    /// </summary>
    private bool failed;

    /// <summary>
    /// The time at which the race began.
    /// </summary>
    private float startTime;

    /// <summary>
    /// The total time penalty in seconds added to the level.
    /// </summary>
    private float timePenalty;

    /// <summary>
    /// The time in seconds which car 0 spends towards each key point after passing the previous key point, indexed by key point.
    /// </summary>
    private float[] keyPointDurations;

    /// <summary>
    /// The total time in seconds which it took car 0 to complete the race.
    /// </summary>
    private float totalDuration;

    /// <summary>
    /// The time in seconds since the start of the race at which car 0 passed the previous key point.
    /// </summary>
    private float prevKeyPointTime;

    /// <summary>
    /// True when the number of Python programs connected to the sync client changed since the last call to Update.
    /// </summary>
    private bool wasConnectedProgramsChanged;

    /// <summary>
    /// The fixed camera(s) which capture the race.
    /// </summary>
    /// <remarks>These cameras are children of the LevelManager game object.</remarks>
    private Camera[] raceCameras;

    /// <summary>
    /// The index of the current active race camera.
    /// </summary>
    private int curRaceCamera;

    /// <summary>
    /// The rate at which time in the simulation progresses, independent of pausing.
    /// </summary>
    /// <remarks>This field is necessary to store the time scale during pausing, when Time.timeScale is set to 0.</remarks>
    private float timeScale;

    /// <summary>
    /// The time in seconds since the race began, accounting for pausing and time scale changes.
    /// </summary>
    private float CurTime
    {
        get
        {
            // Time.time already accounts for changes in the time scale
            return Time.time - this.startTime + this.timePenalty;
        }
    }

    /// <summary>
    /// The number of checkpoints in the current level.
    /// </summary>
    private int NumCheckpoints
    {
        get
        {
            return Math.Max(this.keyPoints.Length - 2, 0);
        }
    }

    private void Awake()
    {
        // If the level info has a negative build index, it was never set, meaning we did not start from the main menu
        // Thus, we should return directly to the main menu
        if (LevelManager.LevelInfo.BuildIndex < 0)
        {
            SceneFlow.Load(LevelCollection.MainMenuBuildIndex, SceneTransition.Cut);
            return;
        }

        LevelManager.instance = this;
        this.simulationMode = LevelManager.LevelManagerMode == LevelManagerMode.Exploration ? SimulationMode.DefaultDrive : SimulationMode.Wait;

        this.raceCameras = this.GetComponentsInChildrenOrdered<Camera>();
    }

    private void Start()
    {
        this.FindKeyPoints();
        this.SpawnPlayers();  // Depends on FindKeyPoints to find the start keypoint
        this.SetTimeScale(LaunchOptions.Current.TimeScale);  // Depends on SpawnPlayers to create the screen manager
        if (!string.IsNullOrEmpty(LaunchOptions.Current.DiagnosticsPath))
        {
            this.gameObject.AddComponent<SimDiagnostics>();
        }
        if (!string.IsNullOrEmpty(LaunchOptions.Current.FrameTimePath))
        {
            this.gameObject.AddComponent<FrameTimeLog>();
        }

        switch (LevelManager.LevelManagerMode)
        {
            case LevelManagerMode.Exploration:
                if (LevelManager.LevelInfo.HelpMessage != null)
                {
                    this.screenManager.ShowMessage(LevelManager.LevelInfo.HelpMessage, Color.white);
                }
                break;

            case LevelManagerMode.Autograder:
                this.autograderManager = GetComponentInChildren<AutograderManager>();

                // First autograder trial for level: set build index, wait for user to start
                if (LevelManager.cachedPythonInterface == null)
                {
                    LevelManager.autograderBuildIndex = LevelManager.LevelInfo.AutograderBuildIndex;
                    AutograderManager.ResetAutograder();
                    this.screenManager.ShowMessage("To begin the autograder, connect a Python program and press START (or enter).", Color.white);
                }

                // Not the first autograder trial for level: load python interface from cache, automatically start
                else
                {
                    this.pythonInterface = LevelManager.cachedPythonInterface;
                    LevelManager.cachedPythonInterface = null;
                    this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
                    this.HandleStart();
                }
                break;

            case LevelManagerMode.Race:
                this.keyPointDurations = new float[this.keyPoints.Length];
                this.screenManager.UpdateTime(0.0f, this.keyPointDurations);
                break;
        }
        
        if (this.pythonInterface == null)
        {
            this.pythonInterface = new PythonInterface();
            this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
            if (this.pythonInterface.StartupError != null)
            {
                this.screenManager.ShowError(this.pythonInterface.StartupError);
            }
        }
    }

    private void Update()
    {
        this.pythonInterface?.ProcessPendingRequests();

        switch (this.simulationMode)
        {
            case SimulationMode.DefaultDrive:
                foreach (Racecar player in this.players)
                {
                    player.DefaultDriveUpdate();
                }
                break;

            case SimulationMode.UserProgram:
                this.pythonInterface.HandleUpdate();
                if (LevelManager.LevelManagerMode == LevelManagerMode.Race && !LevelManager.instance.failed && this.curKeyPoints[0] < this.keyPoints.Length - 1)
                {
                    this.keyPointDurations[this.curKeyPoints[0] + 1] = this.CurTime - this.prevKeyPointTime;
                    this.screenManager.UpdateTime(this.CurTime, this.keyPointDurations);
                }
                break;
        }

        // Handle START and BACK buttons
        if (Controller.IsDown(Controller.Button.START) && Controller.IsDown(Controller.Button.BACK))
        {
            this.HandleRestart();
        }
        else if (Controller.WasPressed(Controller.Button.START))
        {
            this.HandleStart();
        }
        else if (Controller.WasPressed(Controller.Button.BACK))
        {
            this.HandleBack();
        }

        // Handle timeScale change on alt keys
        if (Input.GetKeyDown(Hotkeys.SlowDown))
        {
            this.ScaleTimeScale(0.5f);
        }
        else if (Input.GetKeyDown(Hotkeys.SpeedUp) || Input.GetKeyDown(Hotkeys.SpeedUpAlternate))
        {
            this.ScaleTimeScale(2);
        }

        // Handle exit on escape key
        if (Input.GetKeyDown(Hotkeys.Exit))
        {
            this.HandleExit();
        }

        if (this.wasConnectedProgramsChanged)
        {
            this.screenManager.UpdateConnectedPrograms(this.pythonInterface.ConnectedPrograms);
            if (this.pythonInterface.ConnectedPrograms.Length == 0)
            {
                // If the user forcibly exits all programs, this is equivalent to pressing back
                this.HandleBack();
            }
            this.wasConnectedProgramsChanged = false;
            Debug.Log($"Connected programs: [{string.Join(", ", this.pythonInterface.ConnectedPrograms)}]");

            // Scripted runs (LaunchOptions) start whenever every car has a program, including after a reconnect
            if (LaunchOptions.Current.AutoStart &&
                this.simulationMode != SimulationMode.UserProgram && this.simulationMode != SimulationMode.Finished &&
                this.pythonInterface.ConnectedPrograms.Count(connected => connected) == LevelManager.NumPlayers)
            {
                this.HandleStart();
            }
        }

        // In exploration mode, skip between checkpoints on tab key
        if (Input.GetKeyDown(Hotkeys.SkipCheckpoint))
        {
            if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
            {
                this.curKeyPoints[0] = Math.Min(this.curKeyPoints[0] + 1, this.NumCheckpoints);
                LevelManager.ResetCar(0);
            }
            else if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
            {
                this.screenManager.ShowWarning("Checkpoint skipping (TAB key) is only available in exploration mode.");
            }
        }

        // In exploration mode, reset to current checkpoint on Caps Lock key
        if (Input.GetKeyDown(Hotkeys.ResetToCheckpoint))
        {
            if (LevelManager.LevelManagerMode == LevelManagerMode.Exploration)
            {
                LevelManager.ResetCar(0);
            }
            else
            {
                this.screenManager.ShowWarning("Checkpoint reset (CAPS LOCK key) is only available in exploration mode.");
            }
        }

        // Manage race-specific inputs
        if (LevelManager.NumPlayers > 1)
        {
            this.ManageRaceInputs();
        }
    }

    private void OnDestroy()
    {
        foreach (RenderTexture texture in this.ownedRenderTextures)
        {
            texture.Release();
            Destroy(texture);
        }
        this.ownedRenderTextures.Clear();

        // Release the UDP ports on any unload path that skipped HandleExit, so the next level can bind them
        if (!this.isPythonInterfaceHandedOff)
        {
            this.pythonInterface?.HandleExit();
        }
        if (LevelManager.instance == this)
        {
            LevelManager.instance = null;
        }
    }

    private void OnApplicationQuit()
    {
        this.UpdateBestTimes();
        this.pythonInterface?.HandleExit();
    }


    /// <summary>
    /// Gets the location at which a certain car should be spawned.
    /// </summary>
    /// <param name="carIndex">The index of the car to spawn.</param>
    /// <returns>The (position, rotation) at which the car should be spawned.</returns>
    private (Vector3, Quaternion) GetSpawnLocation(int carIndex)
    {
        // Calculate position offset if there are multiple cars.
        Vector3 offset = Vector3.zero;
        switch (LevelManager.NumPlayers)
        {
            case 2:
                offset = this.twoCarSpawnOffsets[carIndex];
                break;
            case 3:
                offset = this.threeCarSpawnOffsets[carIndex];
                break;
            case 4:
                offset = this.fourCarSpawnOffsets[carIndex];
                break;
        }

        Transform start = this.keyPoints[0].transform;
        return (start.position + offset, start.rotation);
    }

    /// <summary>
    /// Gets the location to which a certain car should be reset.
    /// </summary>
    /// <param name="carIndex">The index of the car to reset.</param>
    /// <returns>The transform of the key point at which the car should be reset.</returns>
    private (Vector3, Quaternion) GetResetPose(int carIndex)
    {
        int keyPointIndex = this.curKeyPoints[carIndex];
        (Vector3 spawnPosition, Quaternion spawnRotation) = this.GetSpawnLocation(carIndex);
        if (keyPointIndex == 0)
        {
            return (spawnPosition, spawnRotation);
        }

        // At a later key point, keep the car's place in the starting formation, turned to the
        // key point's heading, so cars reset at the same checkpoint do not land on each other
        Transform start = this.keyPoints[0].transform;
        Transform target = this.keyPoints[keyPointIndex].transform;
        Vector3 formationOffset = Quaternion.Inverse(start.rotation) * (spawnPosition - start.position);
        return (target.position + target.rotation * formationOffset, target.rotation);
    }

    /// <summary>
    /// Handle keyboard inputs used during a race.
    /// </summary>
    private void ManageRaceInputs()
    {
        // R + number resets that car
        if (Input.GetKey(Hotkeys.ResetCar))
        {
            for (int i = 0; i < LevelManager.NumPlayers && i < 9; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    LevelManager.ResetCar(i);
                }
            }
            return;
        }

        if (this.raceCameras.Length == 0)
        {
            return;
        }

        int prevRaceCamera = this.curRaceCamera;

        if (Input.GetKeyDown(KeyCode.LeftArrow))
        {
            this.curRaceCamera += this.raceCameras.Length - 1;
        }
        else if (Input.GetKeyDown(KeyCode.RightArrow))
        {
            this.curRaceCamera++;
        }
        else if (Input.GetKeyDown(KeyCode.UpArrow))
        {
            this.curRaceCamera = 0;
        }
        else if (Input.GetKeyDown(KeyCode.DownArrow))
        {
            this.curRaceCamera = this.raceCameras.Length - 1;
        }
        this.curRaceCamera %= this.raceCameras.Length;

        for (int i = 0; i < this.raceCameras.Length && i < 9; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
            {
                this.curRaceCamera = i;
                break;
            }
        }

        if (prevRaceCamera != this.curRaceCamera)
        {
            this.raceCameras[prevRaceCamera].enabled = false;
            this.raceCameras[this.curRaceCamera].enabled = true;
        }
    }

    /// <summary>
    /// Spawns the correct number of players and creates the corresponding screen manager.
    /// </summary>
    private void SpawnPlayers()
    {
        this.players = new Racecar[LevelManager.NumPlayers];

        // If there is only one player, spawn a single car and create a HUD as the screen manager
        if (LevelManager.NumPlayers == 1)
        {
            (Vector3 spawnPosition, Quaternion spawnRotation) = this.GetSpawnLocation(0);
            this.players[0] = GameObject.Instantiate(this.playerPrefab, spawnPosition, spawnRotation).GetComponentInChildren<Racecar>();
            this.players[0].SetIndex(0);
    
            Hud hud = GameObject.Instantiate(this.hudPrefab).GetComponent<Hud>();
            this.players[0].GetComponentInChildren<Racecar>().Hud = hud;
            this.screenManager = hud;

            if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder && AutograderManager.LevelInfo.DefaultCameraIndex != 0)
            {
                this.players[0].SetCamera(AutograderManager.LevelInfo.DefaultCameraIndex);
            }
        }

        // If there are multiple players, spawn multiple cars and create a RaceScreen as the screen manager
        else
        {
            RenderTexture[] playerCameraTextures = new RenderTexture[LevelManager.NumPlayers];
            RenderTextureDescriptor textureDescriptor = new RenderTextureDescriptor(LevelManager.raceScreenTextureDimensions[0], LevelManager.raceScreenTextureDimensions[1]);
            for (int i = 0; i < LevelManager.NumPlayers; i++)
            {
                (Vector3 spawnPosition, Quaternion spawnRotation) = this.GetSpawnLocation(i);
                this.players[i] = GameObject.Instantiate(this.playerPrefab, spawnPosition, spawnRotation).GetComponentInChildren<Racecar>();
                this.players[i].SetIndex(i);
                playerCameraTextures[i] = new RenderTexture(textureDescriptor);
                this.ownedRenderTextures.Add(playerCameraTextures[i]);
                this.players[i].SetPlayerCameraFeatures(playerCameraTextures[i], false);
            }

            // Create a render texture for the race cameras
            RenderTexture raceCameraTexture = new RenderTexture(textureDescriptor);
            this.ownedRenderTextures.Add(raceCameraTexture);
            foreach(Camera raceCamera in this.raceCameras)
            {
                raceCamera.targetTexture = raceCameraTexture;
            }

            // Start with only the first race camera enabled
            if (this.raceCameras.Length > 0)
            {
                this.raceCameras[0].enabled = true;
                this.curRaceCamera = 0;
            }
            for (int i = 1; i < this.raceCameras.Length; i++)
            {
                this.raceCameras[i].enabled = false;
            }

            RaceScreen raceScreen = GameObject.Instantiate(this.raceScreenPrefab).GetComponent<RaceScreen>();
            raceScreen.SetCameras(playerCameraTextures, raceCameraTexture);
            this.screenManager = raceScreen;
        }
        this.screenManager.UpdateMode(this.simulationMode);
    }

    /// <summary>
    /// Handles when the user presses the START button.
    /// </summary>
    private void HandleStart()
    {
        this.HandleUnpause();
        if (this.simulationMode != SimulationMode.UserProgram)
        {
            if (this.pythonInterface.ConnectedPrograms.Length > 0)
            {
                this.simulationMode = SimulationMode.UserProgram;
                this.pythonInterface.HandleStart();
                this.screenManager.UpdateMode(this.simulationMode);

                if (this.startTime == 0)
                {
                    this.startTime = Time.time;
                }

                if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
                {
                    this.screenManager.ShowMessage(string.Empty, Color.white);
                    this.autograderManager.HandleStart((IAutograderHud)this.screenManager);
                }
            }
            else
            {
                this.screenManager.ShowWarning("You must connect a Python program before entering User Program mode.");
            }
        }
    }

    /// <summary>
    /// Handles when the user presses the BACK button.
    /// </summary>
    private void HandleBack()
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Race)
        {
            this.TogglePause();
        }
        else if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            if (this.simulationMode == SimulationMode.UserProgram)
            {
                this.screenManager.ShowWarning("Manual driving is disabled during an autograder run.");
            }
        }
        else if (this.simulationMode == SimulationMode.UserProgram)
        {
            this.simulationMode = SimulationMode.DefaultDrive;
            foreach (Racecar player in this.players)
            {
                player.DefaultDriveStart();
            }
            this.screenManager.UpdateMode(this.simulationMode);
        }
    }

    /// <summary>
    /// Handles when the user restarts the current level (START + BACK).
    /// </summary>
    private void HandleRestart()
    {
        // Reload current level with the ReloadBuffer
        this.pythonInterface.HandleExit();
        ReloadBuffer.BuildIndexToReload = SceneManager.GetActiveScene().buildIndex;

        // An autograder restart begins the run again from its first level with a new Python interface
        if (LevelManager.LevelManagerMode == LevelManagerMode.Autograder)
        {
            LevelManager.cachedPythonInterface = null;
            AutograderManager.ResetAutograder();
            ReloadBuffer.BuildIndexToReload = LevelManager.LevelInfo.AutograderBuildIndex;
        }
        this.LeaveLevel(beforeLoad => SceneFlow.Load(ReloadBuffer.BuildIndex, SceneTransition.Wipe, beforeLoad), 1);
    }

    /// <summary>
    /// Handles when the user exits to the main menu (escape).
    /// </summary>
    private void HandleExit()
    {
        this.SetTimeScale(1.0f);
        this.UpdateBestTimes();
        this.pythonInterface.HandleExit();
        LevelManager.cachedPythonInterface = null;
        AutograderManager.ResetAutograder();
        this.LeaveLevel(beforeLoad => SceneFlow.Load(LevelCollection.MainMenuBuildIndex, SceneTransition.Wipe, beforeLoad), 1);
    }

    /// <summary>
    /// Leaves the level (restart, Esc, next autograder trial, autograder summary): this manager
    /// stops updating, so no Python update is sent, and time stops while the cover slides in over
    /// the frozen scene. Time resumes at nextTimeScale right before the load. A refused request
    /// restores both.
    /// </summary>
    /// <param name="load">Starts the SceneFlow load with the given beforeLoad callback; returns false when refused.</param>
    /// <param name="nextTimeScale">Time scale for the next scene.</param>
    private void LeaveLevel(Func<Action, bool> load, float nextTimeScale)
    {
        float previousTimeScale = Time.timeScale;
        this.enabled = false;
        Time.timeScale = 0;
        if (!load(() => Time.timeScale = nextTimeScale))
        {
            this.enabled = true;
            Time.timeScale = previousTimeScale;
        }
    }

    /// <summary>
    /// Toggles whether the game is paused (BACK in evaluation mode).
    /// </summary>
    private void TogglePause()
    {
        if (Time.timeScale > 0)
        {
            Time.timeScale = 0;
            this.screenManager.SetPause(true);
        }
        else
        {
            Time.timeScale = this.timeScale;
            this.screenManager.SetPause(false);
        }
    }

    /// <summary>
    /// Unpauses the game if it is currently paused.
    /// </summary>
    private void HandleUnpause()
    {
        if (Time.timeScale == 0)
        {
            Time.timeScale = this.timeScale;
            this.screenManager.SetPause(false);
        }
    }

    /// <summary>
    /// Adjust the current time scale by a multiplicative factor.
    /// </summary>
    /// <param name="scaleFactor">The number with which to multiply the current time scale.</param>
    private void ScaleTimeScale(float scaleFactor)
    {
        float scaled = Mathf.Max(Mathf.Min(this.timeScale * scaleFactor, 1.0f), LevelManager.minTimeScale);
        if (Time.timeScale == 0)
        {
            // Paused: keep the game paused and apply the new scale when it resumes
            this.timeScale = scaled;
            Time.fixedDeltaTime = Settings.DefaultFixedDeltaTime * scaled;
            this.screenManager.UpdateTimeScale(scaled);
        }
        else
        {
            this.SetTimeScale(scaled);
        }
    }

    /// <summary>
    /// Set the current time scale, the rate at which time progresses.
    /// </summary>
    /// <param name="timeScale">The new value for the time scale.</param>
    private void SetTimeScale(float timeScale)
    {
        this.timeScale = timeScale;
        Time.timeScale = timeScale;
        Time.fixedDeltaTime = Settings.DefaultFixedDeltaTime * timeScale;

        if (timeScale > 0)
        {
            this.screenManager.UpdateTimeScale(timeScale);
        }
    }

    /// <summary>
    /// Initializes keyPoints and curKeyPoint by finding the key points in the level.
    /// </summary>
    private void FindKeyPoints()
    {
        this.keyPoints = FindObjectsByType<KeyPoint>();
        Array.Sort(this.keyPoints);

        // If the level does not have a start key point, create and add a default one
        if (this.keyPoints.Length == 0)
        {
            this.keyPoints = new KeyPoint[] { GameObject.Instantiate(this.defaultStart, Vector3.zero, Quaternion.identity).GetComponent<KeyPoint>() };
        }
        else if (this.keyPoints[0].Type != KeyPoint.KeyPointType.Start)
        {
            KeyPoint start = GameObject.Instantiate(this.defaultStart, Vector3.zero, Quaternion.identity).GetComponent<KeyPoint>();
            KeyPoint[] existingKeyPoints = this.keyPoints;

            this.keyPoints = new KeyPoint[this.keyPoints.Length + 1];
            this.keyPoints[0] = start;
            Array.ConstrainedCopy(existingKeyPoints, 0, this.keyPoints, 1, existingKeyPoints.Length);
        }

        this.curKeyPoints = new int[LevelManager.NumPlayers];

        // Verify that the number of checkpoints listed in the level info is correct
        if (LevelManager.LevelManagerMode != LevelManagerMode.Autograder && LevelManager.LevelInfo.NumCheckpoints != this.NumCheckpoints)
        {
            Debug.LogError($"Incorrect number of checkpoints found for level [{LevelManager.LevelInfo.DisplayName}]: " +
                $"Expected [{LevelManager.LevelInfo.NumCheckpoints}], but found [{this.NumCheckpoints}].");

            LevelManager.LevelInfo.NumCheckpoints = this.NumCheckpoints;
        }
    }

    /// <summary>
    /// Update the level's saved best times with the current times, if necessary.
    /// </summary>
    private void UpdateBestTimes()
    {
        if (LevelManager.LevelManagerMode == LevelManagerMode.Race &&
            LevelManager.NumPlayers == 1 &&
            this.curKeyPoints[0] > 0 &&
            !Settings.CheatMode)
        {
            BestTimeInfo bestTimeInfo = SavedDataManager.Data.GetBestTimes(LevelManager.LevelInfo);

            // Update overall time if we finished the level
            if (this.curKeyPoints[0] == this.keyPoints.Length - 1 && this.totalDuration > 0)
            {
                bestTimeInfo.OverallTime = Mathf.Min(bestTimeInfo.OverallTime, this.totalDuration);
            }

            // Update the times for the checkpoints we completed; an unset (zero) duration is never a best time
            for (int i = 0; i < this.curKeyPoints[0] && i < bestTimeInfo.CheckpointTimes.Length; i++)
            {
                float duration = this.keyPointDurations[i + 1];
                if (duration > 0)
                {
                    bestTimeInfo.CheckpointTimes[i] = Mathf.Min(bestTimeInfo.CheckpointTimes[i], duration);
                }
            }

            SavedDataManager.Save();
        }
    }
}
