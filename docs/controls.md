# Controls

The simulator reads the keyboard or an Xbox-style gamepad. The same list is on the
**Controls** screen.

## Contents

- [Driving](#driving)
- [Level](#level)
- [Camera and Panels](#camera-and-panels)
- [Program Buttons](#program-buttons)
- [Race](#race)

## Driving

| Action | Keyboard | Gamepad |
|---|---|---|
| Throttle | Right Shift | RT |
| Reverse | Left Shift | LT |
| Steer | `A`, `D` | Left stick |
| Lower, raise the maximum speed | `Z`, `/` | LB, RB |

## Level

| Action | Keyboard | Gamepad |
|---|---|---|
| Start the program | Enter | Start |
| Stop or pause | Backspace | Back |
| Restart | Enter + Backspace | Start + Back |
| Main menu | Esc | |
| Slower, faster time | Left Alt, Right Alt | |
| Next checkpoint | Tab | |
| Back to the last checkpoint | Caps Lock | |

## Camera and Panels

| Action | Keyboard or mouse |
|---|---|
| Next view | Space |
| Default view | `C` |
| Zoom | Scroll wheel |
| Show or hide the sensor panels | `H` |
| Show or hide the map and speed | `M` |

In levels where the scroll wheel resizes a cone or turns an AR marker, it keeps doing
that while one is selected.

## Program Buttons

Programs can read these through `rc.controller`. In a race they always read as
released.

| Button | Keyboard |
|---|---|
| A, B, X, Y | `1`, `2`, `3`, `4` |
| LB, RB | `Z`, `/` |
| Stick clicks: left, right | `5`, `6` |
| Triggers: left, right | Left Shift, Right Shift |
| Left stick | `W`, `A`, `S`, `D` |
| Right stick | Arrow keys |

## Race

| Action | Keyboard |
|---|---|
| Reset a car | `R` + the car's number |
| Race cameras | Left and right arrows, or a car's number |
