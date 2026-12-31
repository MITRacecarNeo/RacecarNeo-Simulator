# RacecarNeo-Simulator

_The MIT Beaver Works RACECAR simulation environment_

You can learn more about RacecarSim and download the current version [here](https://sites.mit.edu/mit-racecar/resources/).

> **Note**: As of update v2.9.7, the Racecar Neo Simulator is built using Unity `v6000.4.5f1`. Any older (or newer) versions of Unity are not supported. Migration to a newer version of Unity or opening the project in an older version of Unity may be risky and cause unexpected results.

## Table of Contents
- [Changelog](#changelog)
    - [v2.9.7](#v297-update---car-data-12312026)
    - [v2.9.6](#v296-update---mini-grand-prix-fall-2026-1252026)
    - [v2.9.5](#v295-update---mapped-worlds-1172026)
    - [v2.9.4](#v294-update---new-look-10102026)
    - [v2.9.3](#v293-update---sensors-and-actuators-1092026)
    - [v2.9.2](#v292-update---model-update-1052026)
    - [v2.9.1](#v291-update---unity-6-and-stability-9272026)
    - [v2.8.0](#v280-update---mini-grand-prix-fall-2025-11222025)
    - [pre-v2.8.0](#pre-2870-updates)
- [Getting Started](#getting-started)
- [Repository Contents](#repository-contents)
    - [Racecar Modules](#racecar-modules)
- [Python Interface](#python-interface)
    - [Synchronous Communication Protocol](#synchronous-communication-protocol-used-for-python-scripts)
    - [Asynchronous Communication Protocol](#asynchronous-communication-protocol-used-for-jupyter-notebook)
    - [Send Fragmented](#send-fragmented)
- [Modeling Error](#modeling-error)

## Changelog

### v2.9.7 Update - Car data [12/31/2026]
**Requirements**
- Use racecar_core `v2.9.7-sim`. `v2.9.3-sim` still works, but a program that
  ends with `sys.exit()` freezes the simulator for about 5 seconds.
- Connecting to a physical RACECAR Neo needs driver v0.9.4 or newer. Opening a
  recording from a file needs no car.
- Score codes keep their format.

**Physical car**
- Connect on the Home screen connects to a RACECAR Neo. Join the car's own Wi-Fi
  first, or a network the car is also on. Then turn on Sim Link under Tools on
  the car's home page. The simulated car follows the real one inside the car's
  map; programs do not drive the real car.
- Map a room from the simulator: Start mapping, drive the car around, Save,
  Stop, then Save world to make it a level in Map select > Mapped Worlds.
- Recordings panel: record on the car, then download and open the recording.
- The car turns gray while its position is uncertain or its data is late.

**Recorded drives**
- Map select > Mapped Worlds > Open package turns a recording from the car into
  a level that starts where the drive began.
- View recording shows the drive on its map, colored by speed, with plots,
  topics, and mission steps.
- Floor (mapped world settings): how far the car rolls after its speed is set
  to 0, measured from the stops in a recording. Built-in levels do not change.

**Races**
- Each car's program gets its own camera image. In races with two or more cars
  every program got the same one.
- Cars stop when the race finishes.

**Sensors and Python connection**
- LIDAR and cameras no longer see invisible finish lines, penalty zones, and
  checkpoints in time trial, Grand Prix, and HMC autograder levels.
- racecar_core versions that read 720 LIDAR samples get a full 360 degree scan
  and a notice to update the library.
- A program no longer stops at the start with "unexpected packet with header
  [1]".
- macOS: camera images are sent with a larger buffer, for the camera errors in
  issue 9. Not tested on a Mac yet.
- Color camera images work in players started with `-batchmode`.

**Settings and menus**
- Unity Analytics is off. It was on in earlier releases.
- Car detail is High by default. Saved settings keep their value; choose Low
  or Medium on slower computers.
- Settings > Course ID says where to find the ID.
- Import map accepts paths longer than 32 characters.

### v2.9.6 Update - Mini Grand Prix Fall 2026 [12/5/2026]
**Requirements**
- No change: use racecar_core `v2.9.3-sim`. Score codes keep their format.

**Mini Grand Prix: Fall 2026**
- New course in Map select > Grand Prix: Mini Grand Prix: Fall 2026, for
  Exploration, Race (1 or 2 cars), and Autograder.
- Two cars start side by side on the top lane. The checkpoint gate leads
  into a city grid: follow the blue, green, and red lines, or the
  stoplights at every intersection (orange right, purple left, pink
  straight, red stop).
- Yellow walls lift and lower on a 10 second cycle. Touching any wall
  sends the car back to the last checkpoint it passed.
- The checkpoint and the finish line count only when crossed in the
  direction of the race.

### v2.9.5 Update - Mapped Worlds [11/7/2026]
**Requirements**
- No change: use racecar_core `v2.9.3-sim`. Score codes keep their format.
- BWSI course on Edly: enter the course ID shown on the lab's autograder
  problem in Settings > Course ID (formerly Username).

**Mapped Worlds**
- Import a map made by a ROS 2 robot: Map select > Mapped Worlds > Import
  map, then the path to the map's `.yaml` file (its `.pgm` image in the
  same folder). The map becomes a level with walls, driven with the keyboard
  or a Python program like any Exploration level.
- Each mapped world has its own settings in Map select: wall height (0.3 to
  2.0 m), how many small specks to remove, and whether to close the map's
  open edges. Worlds can be deleted.
- Connecting to a physical RACECAR Neo is not available yet: Connect on the
  Home screen is grayed out.

**Car**
- Real car response (Settings, off by default): the car's speed follows the
  physical car's measured response on firmware v0.9.2. Forward speed
  overshoots the target by up to about 20% before it settles; reverse
  settles about 30% above the target. Off, the car holds the commanded
  speed as before.
- The car brakes a little harder when the speed is set to 0, as measured on
  the physical car: about 0.29 m to stop from 1 m/s (was 0.32 m).
- Remove antenna collider (Settings, on by default): the two antennas
  have no collider, so they do not touch anything and the LIDAR does not
  see them behind the car. Turn it off to see them in the LIDAR scan, as
  on the physical car.
- Tires look solid and stay on the ground in full-lock turns.
- Car detail (Settings): Low, Medium, or High car models, for slower
  computers. Driving and sensors are the same at every level.

**Settings**
- Shell colors per car from numbered swatches, with Sliders, Presets, or a
  shell Code to copy and paste.
- "Empty battery stops the car" is now "Car stops when battery runs out".

**Races**
- Races with 2 to 4 cars show a tile per car with its number, shell color,
  connection, and speed. Click a car's view to give it Space, C, and the
  scroll wheel; the loading card shows "Race | N cars".

**Fixes**
- The score code no longer slides under the Main menu button on the results
  screen.
- Selecting an AR marker in levels whose markers have no highlight no longer
  logs an error.

### v2.9.4 Update - New look [10/10/2026]
**Requirements**
- No change: use racecar_core `v2.9.3-sim`. Sensors, physics, grading, and
  score codes are the same as v2.9.3.

**Menus**
- New main menu with the RACECAR Neo V2 on a turntable, in its saved shell
  color.
- Map select: level cards with pictures, grouped as Sandbox, Labs, Grand
  Prix, Community, and Legacy, with mode tiles (Exploration, Autograder,
  Race) and the number of cars.
- Settings, Best times (with checkpoint splits), and Controls (keyboard and
  controller, from the current key bindings) screens.
- A short splash on launch (any key skips it) and a loading card between
  scenes.
- Before an autograder run, a reminder to set your username while it is
  still "Default".

**HUD**
- Map in the top left (M hides it), lap timer and checkpoint marks in the
  top right, and the drive mode in the top center.
- LIDAR, color camera, and depth windows in the bottom left; dot matrix,
  IMU, battery voltage and current, controller input, the car's body axes,
  and the speedometer in the bottom right. H hides the sensor windows.
- The dot matrix window is on by default for new settings, and the battery
  readout always shows. "Empty battery stops the car" (Settings) only
  affects driving.
- A result card when you finish or fail, with the keys to restart or
  return to the menu.

**Autograder**
- A ring shows the trial's time limit, with marks where each time bonus
  ends. Each trial's score shows briefly before the next trial starts.
- New results screen with a Copy button for the score code.

**Levels**
- Levels on the standard terrain get stands, mountains, and a sky around
  them. The car's camera, depth, and LIDAR readings do not change.

### v2.9.3 Update - Sensors and actuators [10/9/2026]
**Requirements**
- Use racecar_core `v2.9.3-sim` (update the library with the installer) for
  the new sensors and actuators below. Older racecar_core versions still
  connect and read the IMU in their old axes; the new racecar_core on an
  older simulator shows "Download the newest version of RacecarSim".

**Sensors**
- IMU axes match the physical car (REP-103): x forward, y left, z up.
  Acceleration at rest reads (0, 0, +9.81); a left turn is positive about z.
- Magnetometer: Earth's field at MIT, with magnetic north along each
  level's +Z direction.
- Drive encoder speed. With Realism on, it reads the wheels as the car's
  hall encoder does, so wheel slip shows and speeds below about 0.075 m/s
  read 0.
- Battery voltage and current from a 5000 mAh 2S pack that drains while the
  car runs and sags under load.
- Realism adds slowly drifting IMU and magnetometer biases and noise.
- Every sensor can be read from Jupyter (async) as well as from a program.

**Actuators**
- Dot matrix: `set_matrix` and `show_text` (with scrolling) show on an 8x24
  panel when Settings > "Show dot matrix" is on. The panel shows the car's
  idle and mode screens when no program draws on it.
- LED strip: the 84 LEDs in the car's light band, from the front-left end
  around the rear to the front-right end. Without a program they show the
  battery level, as on the physical car.

**Car and settings**
- Battery mode (Settings): stops the car when the battery runs out and shows
  its voltage and current on screen. Autograder levels never stop the car.
- Each car has one shell color (Settings > Car N Shell, with a shiny
  option); the R logo and the beaver stay in their colors. Saved car colors
  reset once to black, blue, green, and purple.
- Camera: Space cycles nine views (chase, overhead, front, 45 degree
  overhead, 45 degree front, both sides, both rear quarters); the scroll
  wheel zooms; C returns to the chase view. In levels where the scroll
  wheel resizes a cone or turns an AR marker, it keeps doing that.

**Levels**
- Parking tasks show the angle and distance readout during autograder runs.

### v2.9.2 Update - Model update [10/5/2026]
**Requirements**
- Python programs need the racecar_core version that reads 1080 LIDAR
  samples per scan; older versions read only the first 720.

**Car**
- The simulated car is the RACECAR Neo V2: its model, measured dimensions,
  mass (2.36 kg) and center of mass, four-wheel drive, and Ackermann
  steering matched to the physical car's full-lock turning circle.
- Physics at real scale: 1 g gravity, suspension, and tire grip. The car
  leans in hard turns, slides when cornering too fast, and can roll with a
  raised center of mass (Lab 6a).
- Speed control as on the physical car: full speed is 4.0 m/s times
  `max_speed` (1.0 m/s at the default 0.25). The car holds that speed,
  reaches 90 percent of it in about 0.4 s, and brakes to a stop when the
  speed is set to 0 (about 0.3 m from 1 m/s, as measured on the car).
  Reverse starts at once.

**Sensors**
- LIDAR: 1080 samples per scan at 7.4 Hz, range 0.05 to 12 m, scan plane at
  the measured 195 mm. It sees the car's antennas behind it, as on the
  physical car.
- Camera at the measured lens height (112.5 mm).
- IMU acceleration measured at the IMU's position on the car, so turns add
  the offset from the center of mass, as on the physical car. Axes match
  racecar_core on the physical car.

**Levels**
- Cones are 23 cm tall so the LIDAR sees them.
- Lab 6a: Roll Prevention uses a higher center of mass so the car still
  rolls at full default speed.
- Fixed: Lab 1's speed task could pass from the car dropping onto the track
  at the start.

**Performance**
- Lower CPU and GPU cost per frame: the depth camera no longer renders the
  scene, depth images use parallel ray casts, and the HUD LIDAR view is
  cheaper. Unused assets removed; opening the project no longer needs
  Blender.

### v2.9.1 Update - Unity 6 and Stability [9/27/2026]
**Requirements**
- The project now opens in Unity 6000.4.5f1 (was 2022.3.62f2).
- macOS builds need macOS 12 or later (was 10.13).
- Python programs must run on the same computer or in WSL 2. To accept a
  program from another computer, set the environment variable
  `RACECARSIM_ALLOW_REMOTE=1` before starting the simulator.

**Autograder**
- Score codes use a new format (starting with `R2`) that cannot be edited
  by hand. Codes from v2.9.0 and earlier keep the old format.
- Each lab has its own level code: Grand Prix 2020, Time Trial 2020, and the
  Greece Time Trials no longer share one.
- Grand Prix 2025, Grand Prix 2026, and Mini Grand Prix: Fall 2025 no longer
  offer an autograder; it could not record a score. They keep Exploration
  and Race.
- Lab 2a, Lab 2b, and Cone Slalom: Regular show maximum scores that match
  their trials (19, 20, and 20).
- Manual driving is disabled during autograder runs; pressing START again
  no longer restarts the trial clock; restarting begins the run from the
  first trial.
- Fixed: scoring after an error, time bonuses, destination stops, and speed
  limit and slalom penalties counted more than once. Score codes no longer
  depend on the computer's number format.

**Races and levels**
- Checkpoints count only in order.
- Best times are saved in a new format. Best times and car colors from
  earlier versions reset once, with a notice on first launch.
- The main menu lists only the modes each level supports.
- Fixed: time-penalty warning in races; in multi-car races each car resets
  to its own start position; errors on loading Lab E and Mini Grand Prix:
  Fall 2025; Greece Time Trial 2025 checkpoint times.

**Sensors**
- IMU linear acceleration includes turning forces and no longer depends on
  frame rate; angular velocity is reported in the car's axes. Programs that
  compared IMU readings against fixed thresholds may need new values.
- Lidar keeps its scan rate in slow motion.
- Camera reads from Jupyter return complete, current frames.

**Python connection**
- A failing or malformed request gets an error reply instead of stopping the
  simulator's connection; one failing program no longer disconnects the
  others. A port already in use is shown on screen.

**Controls and settings**
- macOS and Linux builds choose their own gamepad mapping.
- Settings: Restore defaults can be cancelled.

**Performance**
- Fixed memory growth across level restarts; the color camera no longer
  renders twice per frame.

### v2.9.0 Update - Grand Prix 2026 [7/31/2026]
- Added Final Challenge - Grand Prix 2026 map

### v2.8.4 Bugfix - Autograder [6/27/2026]
- Resolves incompatible autograder versioning number between RACECAR Sim and Edx platform.

### v2.8.3 Update - Micro Grand Prix 2026 [4/2/2026]
- Added Micro Grand Prix 2026 map under "Final Challenge" - For BWSI Autonomous RACECAR Prerequisite Course 2026

### v2.8.2 Update - Greece Time Trial 2026 [3/9/2026]
- Added time trial track under the "Community Levels" tab

### v2.8.1 Update - Checkpoint Bugfix [12/7/2025]
- Fixed an issue where the resetCar function did not work properly upon migration from Unity 2019 to 2022

### v2.8.0 Update - Mini Grand Prix Fall 2025 [11/22/2025]
- Migrated entire project to Unity v2022 and updated lighting objects (sun) for older maps (pre-2019)
- Added Mini Grand Prix Fall 2025 Final Challenge - The Metropolis
- Added "random scenes" feature to `LevelInfo()` to allow level to select a random scene from the provided build array index for race and autograder modes
- Fixed Grand Prix 2020 and Grand Prix 2021 maps having all AR markers be ID 32. Now the AR marker ID for each obstacle will advance by 1 (starting from 0)


### Pre-2.8.0 Updates
- **v2.7.0**: Grand Prix 2025 from BWSI RACECAR Summer 2025 [7/31/2025]
- **v2.6.1**: Added Long Hallway Sandbox Map [7/7/2025]
- **v2.6.0**: Added Mini Grand Prix Spring 2025 Final Challenge [5/17/2025]
- **v2.5.2**: Added Micro Grand Prix 2025 Final Challenge, fixed bugs in Lab E - Stoplight Challenge [3/24/2025]
- **v2.5.1**: Fixed incorrect StartPos offset in Lab D autograder (Driving in Mazes) [2/7/2025]
- **v2.5.0**: Added Community Levels from Greece - Mathisi RACECAR. Time Trial 2025 & Grand Prix 2025 added. [1/17/2025]
- **v2.4.2**: Fixed incorrect scoring in autograder for Labs E-I, updated app logo [11/23/2024]
- **v2.4.1**: Fixed minor bug with Lab E lvl.5 autograder which had incorrect startpos [11/16/2024]
- **v2.4.0**: Added Mini Grand Prix Fall 2024, minor visual changes
- **v2.3.0**: Updated Neo Labs (Lab D - Lab I) with autograder
- **v2.2.0**: Grand Prix 2024 from BWSI RACECAR Summer 2024
- **v2.1.0**: Mini Grand Prix Spring 2024: Speical Course Update
- **v2.0.1**: Minor bug fixes (IMU, Physics)
- **v2.0.0**: Update from MN -> Neo Curriculum, Neo Labs updated, course organization implemented





## Getting Started

RacecarSim is built with Unity and C#. Before you begin, you will need to download Unity [here](https://unity3d.com/get-unity/download). Select the option that says "Download Unity Hub".

Open Unity Hub and install the latest version of Unity in the "Installs" page. In the "Projects" page, click the "Add" button and select the `RacecarSim` directory located at the root of this repository. This will import the RacecarSim project into Unity.

If you installed [Microsoft Visual Studio](https://visualstudio.microsoft.com/) with Unity, you should see a file called `RacecarSim.sln` in `RacecarSim` directory. This is the Visual Studio Solution for the project. Open this in Visual Studio to edit the RacecarSim C# scripts.

Inside of the Unity Editor, you can build RacecarSim from `File -> Build Settings`.

## Repository Contents

You will find the following directories inside of `RacecarSim/Assets`:

- **2D**: Images, including textures, HUD content, etc.
- **Fonts**: Non-standard fonts for use in the HUD and menus.
- **Materials**: Render materials and physics materials.
- **Models**: 3D models.
- **Prefabs**: Pre-made gameobjects containing a hierarchy of models, C# scripts, colliders, and other game elements.
- **Scenes**: The "levels" of the simulation. The "Main" scene provides the main menu, and the other scenes correspond to labs of the [RACECAR course](https://mitll-racecar-mn.readthedocs.io/en/latest/curriculum.html).
- **Scripts**: The C# scripts which control the simulator.
- **Textures**: Render textures to which cameras render, such as the textures to which the color and depth camera render.

Inside of the `RacecarSim/Assets/Scripts` directory, you will find the following organization:

- **(root level)**: Miscellaneous scripts.
- **LevelManagement**: Simple scripts which control objects in a level, such as the finish line.
- **Racecar**: Modules which control the RACECAR and all of its hardware.
- **UI**: Scripts controlling the 2D user interface, including the HUD and menus.

### Racecar Modules

The [`Racecar`](https://github.com/MITLLRacecar/Simulation/tree/master/RacecarSim/Assets/Scripts/Racecar) class (see `RacecarSim/Assets/Scripts/Racecar/Racecar.cs`) controls the RACECAR and roughly mirrors the structure of the [`racecar_core` library](https://github.com/MITLLRacecar/Student/tree/master/library) used by the real RACECAR. The following sub-modules each handle a particular aspect of the car's hardware:

- **`CameraModule`**: Models the color and depth imaging capabilities of the car's camera. The Racecar prefab includes a color camera which renders to a dedicated render texture. `CameraModule` pulls this texture from the GPU when requested. The depth image is created by performing a ray cast at "each pixel" , although this is done at a lower resolution to preserve performance. Both of these operations are quite expensive, so color and depth images are cached per frame.
- **`Controller`**: Handles input from the keyboard and Xbox controller. Xbox controllers are mapped differently per operating system, so this module includes a compilation constant which must be set based on the operating system.
- **`Drive`:** Handles the motors on the car, namely the speed of the rear wheels and the angle of the front wheels. At the moment, this physics is implemented with the Unity [`WheelColider` class](https://docs.unity3d.com/Manual/class-WheelCollider.html).
- **`Lidar`**: Models the 2D LIDAR onboard the car. The LIDAR rotates on top of the car and collects samples through ray casts.
- **`PhysicsModule`**: Models the car's IMU. Angular velocity is taken directly from the car's rigidbody. Linear acceleration is calculated as change in linear velocity, taken from the car's rigidbody.

_The `CameraModule` and `PhysicsModule` are named as such to avoid conflicting with the `Camera` and `Physics` classes provided by Unity._

## Python Interface

RacecarSim communicates with a user's Python program using a custom protocol sent over a UDP connection. This is all handled in the [`PythonInterface`](https://github.com/MITLLRacecar/Simulation/blob/master/RacecarSim/Assets/Scripts/PythonInterface.cs) class (see `RacecarSim/Assets/Scripts/PythonInterface.cs`). On the Python end, this communication is handled by [`racecar_core_sim.py`](https://github.com/MITLLRacecar/Student/blob/master/library/simulation/racecar_core_sim.py) in the `racecar_core` library.

`PythonInterface` has two UdpClients operating on fixed ports. The async client operates on a separate thread and handles asynchronous data requests from Jupyter and connection requests from user programs. Once connection has been established, RacecarSim communicates with the user's program through the synchronous client, which operates on the main thread.

In `PythonInterface`, the `Header` enum declares the reserved messages used in the communication protocol.

### Synchronous Communication Protocol (used for Python scripts)

1. The Python program periodically sends `connect` messages to the RacecarSim async client.
2. The async client receives a `connect` message, records the port of the Python program, and responds with a `connect` message. From now on, communication will occur through the synchronous client.
3. When the user enters "User Program" mode in RacecarSim, the sync client sends a `unity_start` message to Python and blocks to await a response from Python.
4. Python runs the user's `start` function. If the `start` function calls any of the `racecar_core` APIs, these API calls are passed back to the sync client with the corresponding header. For example, if the user calls `rc.camera.get_color_image()`, Python will send the `camera_get_color_image` message to the sync client. RacecarSim then responds with the requested data.
5. Once the Python program finishes executing the user's `start` function, it sends back a `python_finished` message. RacecarSim stops blocking.
6. Once per frame, the sync client sends a `unity_update` message to Python and blocks to await a response from Python.
7. Python runs the user's `update` function. Once again, it passes API calls back to the sync client.
8. When Python finishes executing the user's `update` function, it sends back a `python_finished` message. RacecarSim stops blocking.
9. This process repeats until the user exits or restarts the level in RacecarSim. In either of these cases, the sync client sends a `unity_exit` message to Python.
10. Upon receiving the `unity_exit` message, the Python program closes.

Note that after a connection is established, this protocol is **completely synchronous**: both systems are synchronized to the Unity "update" clock. RacecarSim will always block the main thread until receiving a message from Python (or until a timeout occurs).

### Asynchronous Communication Protocol (used for Jupyter Notebook)

1. Jupyter Notebook send the async client a request for data from a particular sensor (such as a `camera_get_color_image`, `camera_get_depth_image`, or `lidar_get_samples` message).
2. The async client processes receives the request and tells the corresponding sensor on the main thread that data has been requested.
3. In the subsequent Update frame, the main thread updates the data from that sensor.
4. After a short waiting period, the async client reads the updated data and returns it to Jupyter Notebook.

### Send Fragmented

Color images are too large to send in a single UDP packet so are split across several UDP packets. After each packet, RacecarSim blocks until Python responds with the `python_send_next` message, which indicates that it is ready to receive the next fragment.

## Modeling Error

When the "Realism" option is enabled via the settings, a realistic amount of random gaussian error is added to the following sensors:

- depth camera
- LIDAR
- IMU

The error rate is based on the data sheets for these sensors.
