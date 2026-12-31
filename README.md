# RACECAR Neo Simulator

A virtual twin of the **MIT RACECAR Neo V2**, a 1:14-scale autonomous car. Write a
Python program, watch it drive in the simulator, then run the same program on the
real car. You do not need a car to start. It runs on Windows, macOS and Linux.

![Diagram: a Python program drives the simulated car and reads its sensors. The same program drives the real car. Maps and recordings of real drives open in the simulator. The autograder scores course labs.](docs/img/overview.webp)

## Contents

- [Quick Start](#quick-start)
- [Features](#features)
  - [Programs](#programs)
  - [Labs and Autograder](#labs-and-autograder)
  - [Races](#races)
  - [Mapped Worlds](#mapped-worlds)
  - [Recorded Drives](#recorded-drives)
- [Virtual Car](#virtual-car)
- [Levels](#levels)
- [Documentation](#documentation)
- [Changelog](#changelog)
- [License](#license)

## Quick Start

![Four steps: Install, Open, Choose a Level, Run a Program](docs/img/quickstart.webp)

1. **Install.** The installer sets up the simulator, the Python library and the labs.
   It takes about 15 minutes. On Windows, first open PowerShell, run `wsl --install`
   and restart the computer. Then use the Ubuntu terminal.

   ```bash
   git clone https://github.com/MITRacecarNeo/racecar-neo-installer.git
   bash racecar-neo-installer/racecar-student/scripts/setup.sh
   ```

2. **Open.** Close the terminal and open a new one. Start the simulator:

   ```bash
   racecar open_sim
   ```

3. **Choose a Level.** Select **Play**, then **Sandbox** and **Demo World**. Select
   **Start**. Hold the right `Shift` key to drive and steer with `A` and `D`, or use a
   gamepad. [Controls](docs/controls.md) lists every key.
4. **Run a Program.** Start the demo program in the terminal. Then press `Enter` in
   the simulator.

   ```bash
   racecar cd
   racecar sim demo.py
   ```

The [installer repository](https://github.com/MITRacecarNeo/racecar-neo-installer) has
the full instructions, updates and help with problems.

## Features

### Programs

![A red car follows a blue line between walls and colored blocks. Panels show the map, LIDAR, camera, depth image, dot matrix, motion, battery and speed.](docs/img/drive.webp)

Your program reads the car's sensors and sets its speed and steering many times a
second. Panels on the screen show what the car senses while it drives.

- One library, [racecar_core](https://mitracecarneo.github.io/racecar-neo-library/),
  for the simulator and the real car.
- Python programs and Jupyter notebooks.
- Slow motion, pause, and nine camera views.

### Labs and Autograder

![An autograder trial: the car follows a green line. A card shows the task, the points and the time limit.](docs/img/autograder.webp)

Labs teach one skill at a time: mazes, stoplights, line following, parking, slalom
and wall following. The autograder runs a program through a series of trials, shows
the points for each one, and gives a score code to submit to a course.

### Races

![Four cars in red, blue, green and yellow race in one level, each with its own view and speedometer](docs/img/race.webp)

Up to four cars race in one level, each driven by its own program. The simulator
saves the best times with their checkpoint splits.

### Mapped Worlds

![The simulated car drives through a corridor built from a map](docs/img/mapped-world.webp)

Turn a real room into a level. Connect to a RACECAR Neo, drive it around the room to
make a map, and practice in the result. You can also import a map from another ROS 2
robot. While connected, the simulated car follows the real one. The
[car data guide](https://mitracecarneo.github.io/racecar-neo-library/guides/car-data.html)
has the steps.

### Recorded Drives

![The recording viewer with a sample drive: its path on a map, colored by speed, beside plots of speed and drive commands](docs/img/recording.webp)

Open a recording from the car to see its path on the map, plots of its sensors, and
the steps of a mission. The file opens without a car.

## Virtual Car

![The car with labels: dot matrix, LED strip, battery, wheel encoder, LIDAR, camera, IMU and drive](docs/img/car.webp)

The simulated car has the size, mass, steering and sensors of the real one. Turn on
sensor noise in **Settings** to practice with imperfect readings. Shell colors are
yours to choose. [Virtual Car](docs/virtual-car.md) lists every sensor and its limits.

## Levels

![Twelve of the levels: Grand Prix courses, labs, sandboxes and community tracks](docs/img/levels.webp)

| Group | Levels | Purpose |
|---|:---:|---|
| Sandbox | 6 | Free driving, and practice with one sensor at a time |
| Labs | 6 | The labs of the current course |
| Grand Prix | 15 | Final race courses from 2020 to 2026 |
| Community | 3 | Tracks from the RACECAR course in Greece |
| Legacy | 14 | Labs of earlier courses |
| Mapped Worlds | Yours | Rooms and tracks you map or import |

[All levels](docs/levels.md)

## Documentation

| Document | Covers |
|---|---|
| [Controls](docs/controls.md) | Keyboard and gamepad |
| [Levels](docs/levels.md) | Every level, its modes and number of cars |
| [Virtual Car](docs/virtual-car.md) | Sensors, drive, displays and realism settings |
| [Python Protocol](docs/python-protocol.md) | How programs talk to the simulator |
| [Development](docs/development.md) | Opening the Unity project, its folders, tests and builds |
| [Changelog](docs/changelog.md) | Every release |
| [Library reference](https://mitracecarneo.github.io/racecar-neo-library/) | Every function for your programs |
| [Car data guide](https://mitracecarneo.github.io/racecar-neo-library/guides/car-data.html) | Connecting to a real car, maps and recordings |

Found a problem? [Open an issue](https://github.com/MITRacecarNeo/RacecarNeo-Simulator/issues)
with the simulator version, your operating system and what happened.

## Changelog

- **2.9.7** (2026-12-31): connection to a real RACECAR Neo, levels from recorded
  drives, the recording viewer, and a separate camera image for each car in a race.
  Needs racecar_core `v2.9.7-sim`.
- **2.9.6** (2026-12-05): the Mini Grand Prix: Fall 2026 course.

[Full changelog](docs/changelog.md)

## License

GPLv3; see [LICENSE](LICENSE).
