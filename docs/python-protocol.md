# Python Protocol

How a Python program and the simulator exchange data. Programs do this through the
[racecar_core](https://github.com/MITRacecarNeo/racecar-neo-library) library; read this
page only to change the library or the simulator.

The simulator side is `RacecarSim/Assets/Scripts/NonMonoBehavior/PythonInterface.cs`.
The library side is `library/simulation/racecar_core_sim.py`.

## Contents

- [Ports](#ports)
- [Connection](#connection)
- [Program Loop](#program-loop)
- [Notebook Requests](#notebook-requests)
- [Messages](#messages)
- [Color Images](#color-images)
- [Errors](#errors)

## Ports

| UDP port | Used for |
|---|---|
| 5064 | Connection requests, and requests from Jupyter notebooks |
| 5065 | The program loop, in step with the simulator's frames |

The simulator accepts programs on the same computer and in WSL 2. To accept other
computers, set the environment variable `RACECARSIM_ALLOW_REMOTE=1` before starting it.

## Connection

1. The program sends `connect` to port 5064 with its protocol version, again and again
   until it gets an answer.
2. The simulator gives the program a free car and answers with `connect`.
3. All further messages use port 5065.

## Program Loop

```
 Simulator                               Python program
     │ ── unity_start ───────────────────────> │ start()
     │ <── requests, for example               │
     │     lidar_get_samples ───────────────── │
     │ ── replies ───────────────────────────> │
     │ <── python_finished ─────────────────── │
     │                                         │
     │ ── unity_update (every frame) ────────> │ update()
     │ <── requests ────────────────────────── │
     │ ── replies ───────────────────────────> │
     │ <── python_finished ─────────────────── │
```

The simulator waits for `python_finished` before it draws the next frame, so a slow
program slows the simulator down. After 5 seconds without a message it disconnects the
program and shows an error. Other programs stay connected.

When the user leaves or restarts the level, the simulator sends `unity_exit`. A program
that ends sends `python_exit`.

## Notebook Requests

Notebooks have no loop. They send single requests to port 5064, and a background thread
answers from the first car. It answers the camera, LIDAR, motion, encoder and battery
requests, and accepts the dot matrix and LED commands.

## Messages

The first byte of every request is its number in the `Header` enum of
`PythonInterface.cs`. The library has the same list. Add new messages at the end:
changing the order breaks every older library.

| Request | After the first byte | Reply |
|---|---|---|
| `drive_set_speed_angle` | 3 unused bytes, speed and angle (2 floats) | None |
| `drive_set_max_speed` | 3 unused bytes, maximum speed (float) | None |
| `lidar_get_samples` | | 1080 floats, cm |
| `camera_get_color_image` | | The image in 32 parts |
| `camera_get_depth_image` | | One float for each pixel, cm |
| `physics_get_linear_acceleration` | | 3 floats, m/s^2 |
| `physics_get_angular_velocity` | | 3 floats, rad/s |
| `physics_get_magnetic_field` | | 3 floats, T |
| `physics_get_encoder_speed` | | Float, m/s |
| `physics_get_battery_voltage` | | Float, V |
| `physics_get_battery_current` | | Float, A |
| `display_set_matrix` | 24 bytes: 8 rows of 24 bits | None |
| `display_show_text` | Length (1 byte), ASCII text | None |
| `led_set_pixels` | 252 bytes: red, green and blue for 84 LEDs | None |

## Color Images

A color image is too large for one UDP packet, so it is sent in 32 parts. The program
answers each part with `python_send_next`, and the simulator then sends the next one.

## Errors

An error message is two bytes: `error` and a code.

| Code | Meaning |
|---|---|
| `generic` | A request the simulator does not know, or a damaged one |
| `timeout` | No message for 5 seconds |
| `python_exception` | The program stopped with an error |
| `no_free_car` | Every car in the level has a program |
| `python_outdated` | Update the library |
| `racecarsim_outdated` | Update the simulator |
| `fragment_mismatch` | Parts of an image arrived out of order |
