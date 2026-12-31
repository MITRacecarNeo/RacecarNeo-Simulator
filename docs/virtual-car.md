# Virtual Car

The simulated car is a model of the RACECAR Neo V2: its measured size, a mass of
2.36 kg, four-wheel drive, Ackermann steering, suspension and tire grip.

## Contents

- [Sensors](#sensors)
- [Drive](#drive)
- [Displays](#displays)
- [Battery](#battery)
- [Settings](#settings)

## Sensors

| Sensor | Readings | Limits |
|---|---|---|
| LIDAR | 1080 distances around the car, 7.4 scans per second | 0.05 to 12 m. 0 means no reading. |
| Color camera | 640 x 480 image | |
| Depth camera | Distance for each pixel. The size depends on **Depth resolution**. | About 0.1 to 10 m. 0 means no reading. |
| Accelerometer | Three axes: x forward, y left, z up | Reads (0, 0, 9.81) m/s^2 at rest |
| Gyroscope | Three axes, positive to the left about z | |
| Magnetometer | Earth's field at MIT | North is the same direction in every level |
| Wheel encoder | Speed in m/s, negative in reverse | |
| Battery | Voltage and current | |

The [library reference](https://mitracecarneo.github.io/racecar-neo-library/) has the
function for each one.

## Drive

`rc.drive.set_speed_angle(speed, angle)` takes two values from -1 to 1. Full speed is
4.0 m/s times the maximum speed, which starts at 0.25. A program that does not change
it drives at up to 1.0 m/s. The car brakes when the speed is 0 and stops about 0.3 m
later from 1 m/s.

The car leans in hard turns and slides when it corners too fast.

## Displays

- **Dot matrix:** 8 x 24 LEDs for text and pictures. Turn on **Dot matrix on HUD** to
  see it on the screen.
- **LED strip:** 84 color LEDs around the car. Without a program they show the battery
  level.

## Battery

A 5000 mAh pack drains while the car runs, and its voltage drops under load. The car
keeps driving when it is empty, unless **Car stops when battery runs out** is on.

## Settings

| Setting | Effect |
|---|---|
| Sensor noise | Adds the errors a real sensor has |
| Real car response | Speed overshoots and settles as measured on the real car |
| Remove antenna collider | Hides the car's two antennas from the LIDAR |
| Hide other cars in camera | Other cars do not appear in the camera image |
| Depth resolution | Size of the depth image. Lower is faster. |
| Car detail | Detail of the car model. Lower is faster and does not change driving. |
| Shell/Team Color | Color of each car |
