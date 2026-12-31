# Development

How to open, change, test and build the simulator. To use it, follow the
[Quick Start](../README.md#quick-start) instead.

## Contents

- [Unity Project](#unity-project)
- [Branches](#branches)
- [Folders](#folders)
- [Tests](#tests)
- [Builds](#builds)
- [Contributions](#contributions)

## Unity Project

1. Install [Unity Hub](https://unity.com/download).
2. Install Unity **6000.4.5f1** from Unity's
   [download archive](https://unity.com/releases/editor/archive). Other versions are
   not supported.
3. Clone the `main` branch:

   ```bash
   git clone --single-branch https://github.com/MITRacecarNeo/RacecarNeo-Simulator.git
   ```

4. In Unity Hub, add the `RacecarSim` folder and open it. The first import takes
   several minutes.
5. Open `Assets/Scenes/Main.unity` and press Play.

## Branches

| Branch | Contents |
|---|---|
| `main` | This page and the Unity project |
| `windows`, `mac`, `linux` | The built simulator. The installer downloads these. |

## Folders

Folders in `RacecarSim/Assets`:

| Folder | Contents |
|---|---|
| `Scenes` | The main menu and every level |
| `Prefabs` | The car and the parts levels are built from |
| `Models`, `Materials`, `Textures`, `Shaders`, `Terrain`, `2D`, `Fonts` | Art |
| `UI`, `Resources` | Menus, the HUD, and pictures of the levels |
| `Scripts` | The C# code |
| `Tests` | Automated tests |

Folders in `RacecarSim/Assets/Scripts`:

| Folder | Contents |
|---|---|
| `Racecar` | The car: drive, camera, LIDAR, motion sensors, controller |
| `LevelManagement` | Level rules, checkpoints, moving objects, the autograder |
| `NonMonoBehavior` | The Python connection, the list of levels, saved data |
| `CarLink` | The connection to a real car, maps and recordings |
| `UI` | Menus, the HUD and the race screen |
| `Static` | Settings, hotkeys, launch options |
| `Editor` | Build and asset tools |

`Racecar.cs` holds one module for each part of the car, in the same groups as the
library: `rc.lidar` in Python reads what `Lidar.cs` measures.

`LevelCollection.cs` lists every level. Its build indices must match the scene order
in the build settings, so add new scenes at the end.

One Unity unit is 0.1 m.

## Tests

Open **Window > General > Test Runner**. EditMode tests run at once. PlayMode tests
are skipped unless the editor was started with `-racecarsim-data-dir FOLDER`, which
keeps them away from your saved data.

## Builds

Select **RacecarSim > Build All Players**. It builds Windows, macOS and Linux, and
needs the build support module of each one from Unity Hub. Builds made without the
course's autograder key run normally but give no score codes.

## Contributions

Fork the repository and make a small, focused change on its own branch. Open a pull
request into `main` that says what you changed and why.
