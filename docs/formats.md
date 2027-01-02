# What the keyboard stores

This file, the code and its tests are the only source for how this app reads and writes. It covers the Corsair Clipper Pro Mini 60
(USB 1b1c:2b31) with firmware 2.0.70. [vanguard.md](vanguard.md) has what is different on the Vanguard Pro 96. Change it together with the code.

Each fact has a letter that says how it is known:

- **R**: on the real keyboard. It came that way, or it was stored there by this app or an earlier experiment and then read back as meant, by
  Web Hub too.
- **F**: found in the firmware by running it in an emulator. See [firmware.md](firmware.md).
- **W**: seen in Corsair's Web Hub (V 1.2.42): how it writes this, or that it read our bytes as we meant them.
- **A**: assumed. Nothing outside this project has confirmed it.

R and W show that something is stored and read as meant. They don't show how it feels when typing, unless that is mentioned.
Numbers are little-endian. `..` is a two-byte file number.

## Files

| File | What | Known |
|---|---|---|
| 15 | List of profiles: `13 00`, a two-byte count, then the number of each profile file, at most five | R (read), W (written) |
| 72 | Distances of Game Mode | R |
| 28000 to 31129 | Profiles and their parts, made by the keyboard or Corsair's software | R |
| 29500 to 30499 | This app's own files, in ten banks of 100 | R |
| 30500 to 30509 | Profiles that this app creates | A |

A file has at most 4096 bytes: a longer one damages the next (F). Every file takes at least 4096 bytes of the storage (F).

### Profile

| Position | What | Known |
|---|---|---|
| 0 | `1e f1` | R |
| 2 | Time of the last change, seconds since 1970, four bytes | R |
| 6 | Key actions `..`, or 0 for none | R |
| 8 | Colours and options `..` | R |
| 12 | Lighting list `..` | R |
| 14 | Key switches `..` | R |
| 20 | Custom curves of the controller `..`, or 0 for none | F |
| 24, 26 | Press distances `..`, second press distances `..` | R |
| 30 | Length of the name in bytes, 1 to 14 | R |
| 32 | The name in UTF-8, then a 0 | R |
| end, end + 2, end + 4 | Release distances `..`, second release distances `..`, Rapid Trigger `..`; end is 33 + length | R |

- Other positions up to 28 are 0 in every profile seen (R). End + 6 can name a list of more FlashTap pairs (F). The app refuses to change a profile
  that uses any of them.
- Without a reference at end + 6, the seventh and eighth byte of the name count as a file number (F).

### Lighting list and layers

List: `69 6c`, a two-byte count, then for each layer `08 00 ..` (R). At most five layers (F, R).
Each layer has its own keys. A key that is in several shows the first of them in the list (F). The app gives each key to one layer only.

Layer (R, and F for what is accepted):
`type (2, high byte first)  flags  speed  direction  00  count of colours  colours  count of keys  keys`.
A colour is opacity, blue, green, red. A still colour is type `7e 20` with flags 1, speed 0 and direction 0.
The effects with their directions and colours are in `LightingLimits`. The keyboard leaves out a layer that it doesn't accept, without an
error (F). Speeds are 3 to 5 (F). Directions: 1 down, 2 up, 4 right, 5 left, 6 clockwise, 7 anticlockwise (W).

### Key actions

Map: `75 00 00 00`, then for each key its code, the number of actions, and ten bytes for each action (R for a remap):
`flags (2)  file ..  options (4)  delay (2)`.
A key has one action for each value of flags, and codes go up to 145 (F).

| Action | Flags | Options | Delay | Known |
|---|---|---|---|---|
| Sends something else | 0 | 41 | 0 | R |
| The same, with Fn | 1 | 41 | 0 | R |
| Tap | 200 | 7000 | 0 | R |
| Hold | 40 | 8004, and 80000 when another key also makes it a hold | 50 to 1000 ms | R |
| Tap Lock | 0 | 8009 | 150 | R |
| Part of a controller | 0 | 41 | 0 | F |
| Macro or text | 0 or 1 | 31, and 40 to stop a macro when the key is let go | 0 | R, and F for 40 |
| Several actions, first to fourth | 200, 40, 80, 100 | see below | 0 | R |

Flags and options are in hexadecimal. The times of several actions are bits that are added up (W):

| Point | Starts | Only there | Until there |
|---|---|---|---|
| Press | 1 | 80 | |
| Deep press | 100 | 400 | 10000 |
| Deep release | 200 | 800 | 20000 |
| Release | 2 | 40 | 40000 |

Files of actions:

| Contents | What | Known |
|---|---|---|
| `6e 07 01 00 00 00 00 00`, count 1 or 2, HID usages | Keys | R |
| `6e 07 02 00 00 00 00 00`, button: 1 left, 2 right, 3 middle, 4 back, 5 forward | Mouse button | R |
| `6e 07 03 00 00 00 00 00`, consumer usage (2) | Media key | R |
| `6e 07 05 00 00 00 00 00`, number (2), 0 to 24 | Part of a controller, see "Controller" | F |
| `ac 03 00 00 00 00`, length (2), eight zeros, ASCII | Typed text, 1 to 200 letters (our limit) | R |
| `ac 30`, number of blocks (2), twelve zeros, blocks of eight bytes | Macro, up to 400 steps (our limit) | R |

Steps of a macro: `01 usage` down, `02 usage` up, `0c ms` a wait below 256, `07 ms (2)` a longer one. A step never crosses the end of a
block: zeros fill the rest (W). When the last byte of the file is 1 or 2 and no part of a step, the macro starts again at its end (F). With all zeros
there it plays once, also with option 40: that was seen on the real keyboard. So a macro that repeats while the key is held needs both, and with only
the last byte it would go on after the key is let go. The app writes 2, in a block of its own when the last one is full, and shows a macro as repeating
only when it has both. Web Hub also has steps for the mouse, the wheel and waits over 65535 ms, which the app doesn't make.

### Key switches

`af 0b`, then a byte for each key code (R). Bit 1 is the key's own action, bit 2 its action with Fn, and bit 20 its normal behaviour, which
a deep press turns off (W). Setting an action clears its bit (R for a remap). 0 usually means that there is no such key.

### Distances and Rapid Trigger

- Distances: `30 00`, count, then for each key: code, 1 when on, tenths of a millimetre (R). A press is 0.2 to 3.8 mm, and its release is
  0.1 mm less (R for one key).
- A deep press uses the second distances in the same way, 0.4 to 3.6 mm, with its release 0.1 mm less. Off is 3.2 mm in the files this app writes, and 3.0 mm in new ones from the factory (R).
- Rapid Trigger: `36 00`, count, then for each key: code, flags, press distance, sensitivity of press and of release in tenths. Flag 1 is
  on, 2 is continuous (R).

### Colours and options

`3d d4`, a two-byte count, then for each a two-byte number and four bytes (R). Colours are blue, green, red, 0. Numbers are decimal here.

| Number | What | Known |
|---|---|---|
| 73 | Colour of the profile, used in .cprofile files | W |
| 93, 158, 159, 207, 279 | Colours of the indicator lights, named in `ProfileEditor` | R |
| 126 to 129, 283 to 290 | Controller, see below | F |
| 251 to 255 | FlashTap: on, mode (0 neutral, 1 last, 2 first), colour, first key, second key | R |

### Controller

The firmware can be a game controller as well. All of this is F: it was worked out and run in the emulator. What was tried on a real keyboard is in "What worked on the real keyboard".

- Property 282 turns it on for the whole keyboard. Which keys belong to it is part of each profile, as a key action.
- The parts, from 0: A, B, X, Y, Back, Start, left and right bumper, left and right trigger (8, 9), D-pad left, right, up, down, left and right stick click,
  left stick left, right, up, down (16 to 19), right stick the same (20 to 23), Guide (24).
- The key's own switch stays on. So the key types as usual while the controller is off.

| Number | What | Without it |
|---|---|---|
| 126, 127 | Curve of the left and of the right trigger | 2 |
| 128, 129 | Curve of the left and of the right stick | 2 |
| 283, 284 | Left stick: one fixed angle for diagonals, and that angle, 0 to 90 degrees from level | 0, 45 |
| 285 | Left stick: square, so that corners reach the full value in both directions | 0 |
| 286 | Left stick: of two opposite keys the deeper one counts alone. Otherwise one is taken off the other | 0 |
| 287 to 290 | The same for the right stick | |

- Curves: 0 custom, 1 slow start, 2 and 5 linear, 3 S-shaped, 4 fast start. The firmware works them out in whole percent.
- File with the custom curves: two bytes that the firmware doesn't check, the number of curves, then for each: 0 left stick, 1 right stick, 2 left trigger or 3 right trigger, the number of
  points (2 to 16), and for each point how far the key is pressed and what is sent, in percent. The first is a share of the sensor's signal, see "Controller" in [firmware.md](firmware.md). 3 to 256 bytes.
- The app writes all these options in a profile that has any of them.

### Game Mode, file 72

`63 00`, then flag and distance for each of press, release, second press and second release (flag 1 on, 2 off; the app keeps the second pair as it
is), Rapid Trigger flags as above, the depth where Rapid Trigger starts, sensitivity of press and of release (R). With 250 on, every key gets these values
while Game Mode is on (F). The app writes the press distance as that depth too, like Web Hub. A new keyboard has 1.0 mm there and 2.0 mm as the press
distance (R), so only a backup has the exact file, and only the guided test puts it back.

## Properties

Each has four bytes. R unless it says otherwise. What the firmware accepts is in [firmware.md](firmware.md). After a write, the first read can
still give the old value, and one 0.3 s later the new one (R).

| Number | What |
|---|---|
| 1 | Polling rate, 1 to 7 for 125, 250, 500, 1000, 2000, 4000, 8000 Hz. The keyboard takes a new one (R) |
| 2 | Brightness, 0 to 1000 in steps of 100 |
| 3 | Mode: 1 normal, 2 while a program writes (R). **Anything else starts a bootloader (F)** |
| 19 | Firmware version (R) |
| 62 | Free space in bytes (R) |
| 65 | Layout, 2 for ISO (R) |
| 69 | Win lock |
| 99, 155, 156, 278 | Lights for Win lock, Caps Lock, Scroll Lock and Rapid Trigger: 2 on, 0 off |
| 110 | Position of the profile in use (R) |
| 225 | Game Mode is on. Never written |
| 227, 228, 234 | Game Mode light: on, colour, brightness 0 to 1000 |
| 229, 239 | Polling rate in Game Mode, and whether it has its own. Written only in mode 1 and while Game Mode is off |
| 235, 238 | Win lock in Game Mode, animation when it is switched |
| 236, 250 | Rapid Trigger in Game Mode, own press distance in Game Mode |
| 256 to 260 | FlashTap in Game Mode: on, mode, colour, two keys |
| 282 | Controller: 0 off, 1 Xbox controller, 2 standard gamepad. Add 4 when its keys also type, and 8 when the other keys still type (F). 13 and back to 0 worked on a real keyboard |

## Files on the PC

- **Backup** (`tombo-backup`), **profile** (`tombo-profile`), **keyboard settings** (`tombo-keyboard`) and **Game Mode**
  (`tombo-game-mode`): this project's own JSON formats, version 1. The app opens files of version 1 whoever made them.
  Until January 2027 the names began with `clipper-`, also that of the list of games. The app opens those as well, and writes only the new ones.
- **Profile, version 2**: version 1 with up to three more sections, which are never stored on the keyboard: `note` (text), `sources` (web addresses) and `programs` (full paths of .exe
  files on a drive). A file without them is still written as version 1, so that earlier versions of the app open it. `tombo help format` describes every section.
- **Profile, version 3**: version 2 with a section `controller` or with parts of a controller in `remap`. **Keyboard settings, version 2**: version 1 with `controller`, when it isn't off.
  Files without them are still written in the earlier versions.
- **List of games** (`tombo-game-rules`, version 1): `games.json` in the app's own folder. `isOn`, and `games` with the full path of a `program` and the
  number of its `profile` file. Numbers in the folders of the path may differ, and an exact path goes first. Only this app reads it. A list that can't be read counts as empty.
- **Corsair's .cprofile**: all W. A file that Web Hub made of a profile with two still colours and a few simple key actions opens in the app with every part as the
  keyboard stores it, and the app writes the same file, letter for letter. For one made-up profile with macros, text, Tap Lock and several actions, a file
  written this way was the same as Web Hub's own, and Web Hub opened it. Web Hub also opened a file from this app's own code on 29 December 2026, and showed all that was
  looked at: the colour of a key, a key that sends another, tap and hold, a macro, a macro that repeats while held, typed text, Tap Lock, a press distance and FlashTap. JSON with `schemaVersion` 1, `pid` "2b31",
  `deviceType`, `firmwareVersion`, `profileName`, `color`, `features` "111001110000", the parts in `m8z1` and a checksum in `z3x9`.
  - Bytes are disguised as (b + 3) × 3 and written in base64.
  - Parts: `x7f2` colours and options, `p3k9` lighting list with its layers in `r8w4`, `q5j1` key actions with their files in `b2h6` and an
    empty `m4p8` (there in the file with macros, text, Tap Lock and several actions, not in the one with simple actions, so the app writes it only when an
    action file isn't a simple one), `y9c3` key switches, `d4g8` and `f1l7` press distances, `n6m2` and `k3a9` release distances, `v8t5` Rapid Trigger.
  - A layer or action file has its position in `t9v3` (four bytes) and its contents in `u2k7`.
  - Checksum: SHA-256 in hexadecimal of the JSON without spaces and without `profileName`, `color` and `z3x9`.

## What worked on the real keyboard

Saved by this app, and then tried by a person typing on it (28 December 2026 to 2 January 2027, firmware 2.0.70, ISO layout). Each was tried once or a few
times, on the keys named here. The other ones of a kind are stored in the same way but were not tried.

| Kind | What was tried |
|---|---|
| Lighting | The colour of one key, and a rainbow |
| Effects on chosen keys | A rainbow wave on W, A, S and D, a colour pulse on 1 to 5, type gradient on H, J, K and L, and blue on all others: four layers. Pressing H, J, K and L lights them, and F and G stay blue when pressed |
| Key actions | One key that sends another, one mouse button (Forward), one media key (Mute), one combination (L Shift + 1), one key that does nothing |
| With Fn | One letter that sends a digit |
| Tap and hold | One letter: itself when tapped, a digit after 300 ms |
| Tap Lock | Right Shift |
| Macros | One letter: a digit, a wait of 600 ms and another digit |
| Macros that repeat while the key is held | One letter: a digit and a wait of 200 ms. It stops when the key is let go |
| Typed text | One letter that types letters, a space and digits |
| Several actions on one key | One letter: one digit from press to release, another from deep press to deep release |
| Press distance | One key |
| Rapid Trigger | One letter, 0.5 mm, not continuous |
| FlashTap | Two letters, the last one wins |
| Indicator colours | Caps Lock |
| Brightness, Win lock, indicator lights | 20 or 80 %, Win lock changed, the light for Caps Lock changed |
| Polling rate | Changed to 500 or 1000 Hz, and typing still works. Not the higher ones |
| Game Mode | Switching with Fn+G, the light with another colour, Win lock, FlashTap with two letters where the last one wins, a press distance of 3.0 mm with Rapid Trigger on, the animation changed |
| Polling rate in Game Mode | One of its own, 500 or 1000 Hz. Typing works after switching to Game Mode and back |
| Being a game controller | Session 6 of the guided test, 2 January 2027: an Xbox controller with no keys on it and all keys still typing (13 in property 282), and off again. Typing and lights stay as they were, also after unplugging, and Windows lists one controller more, at rest. Not the standard gamepad, keys that stop typing, or keys on the controller |
| Keys on the controller | Session 7 of the guided test, 2 January 2027: one key each for the left trigger, the right trigger, the left stick to the right, and A. The first three had a press distance of 0.2 mm and no Rapid Trigger. Trigger and stick follow the key gradually in Windows, a custom curve that jumps at 50 % works, and all four still type. Not the other parts and curves, and no fixed diagonals |
| Name | A new name was stored and read back |
| Repairing press distances | One profile without complete distances of its own (`HasStandInDistances`) got them, and its keys work |
| Deleting a profile | The last of five. The other four still had their lights and typed |
| Creating a profile | The deleted one, made again from a backup in the same place. It was read back complete, and works. A copy, and a new profile with the default settings, were made with the app on 30 December 2026, and work |
| Choosing the profile in use, and moving a profile | Done with the app on 30 December 2026. Both worked, and "Active" in the app changed as expected. Which profiles and places were tried wasn't noted |
| Switching for games | Done with the app on 31 December 2026. It worked. Which games were tried, and whether a key press was missed, wasn't noted |

Except for the repair and what was done with the app, what was there before was put back every time and compared as a whole. The profile that was created again has a new change time and
new file numbers.

At first, a macro that should repeat while its key is held played only once: it had option 40 but zeros at its end.

## What the firmware can't check

| What | How it is checked now | Still needed |
|---|---|---|
| .cprofile files | Own tests from the description above, one file from Web Hub, read and written the same, and one from here opened in Web Hub | Several actions on one key, animated effects |
| How Web Hub shows a profile that this app saved | Not | Look at one in Web Hub |
| The app's own JSON files | Own tests | |
| The window | `tests/ui/ui-tests.ps1` with the simulated keyboard | |
| Whether this app's saves work on a real keyboard | See "What worked on the real keyboard" | Each kind in `UntriedChanges` and `NewKinds` |
| How it feels: timing of macros, taps and holds, Rapid Trigger, effects | Not | Someone typing on it |
| USB, unplugging, sleep of the PC | Failures at every step with the simulated keyboard | |
