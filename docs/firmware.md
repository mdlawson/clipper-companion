# What the firmware does

Firmware 2.0.70 of the Clipper Pro Mini 60, found by reading it and by running it in an emulator. Where only the code
was read, it says "read". The emulator has no USB, no key scanning and no timing, so nothing here says how the keyboard feels.
"Real" means that the real keyboard has shown it too.

The firmware of the Vanguard Pro 96 has limits of its own: see [vanguard.md](vanguard.md).

Corsair's firmware, parts of it and recorded answers from it are never committed. See [the tests](../tests/Tombo.Firmware.Tests/README.md).

## Lighting layers

- It has six slots for running layers, but clears only five when it loads a profile. So five is the limit, which is also what Corsair's
  product page says. (Real)
- With six, the first layer of the list keeps running after the next save or profile change, on memory that now holds other things. It
  crashes when that layer has no colours of its own and the new first layer has some. (Real)
- After a crash the keys, the lights and USB stop until the keyboard is unplugged.
- More than 32 layers crash at once, each time the profile loads. (Real: this once needed a factory reset. Never try it.)
- A layer with settings it doesn't accept is left out, without an error.
- An effect changes only the keys of its own layer. Keys in no layer stay dark. (emulated, for every effect that needs no typing)
- A key that is in several layers shows the first of them in the list. (emulated)
- Up to five layers of any mix of effects and still colours, with different keys, loaded one set after the other without a crash. (emulated)
- Type ripple and type gradient stay dark in the emulator, because it has no key scanning. On the real keyboard, type gradient lit its own keys when they were pressed, and other keys kept their colour. (Real)

| Effect | Flags and colours | Directions |
|---|---|---|
| still | 1 with one or more; speed 0 | 0 |
| horizon, rainbow wave | none | 1, 2, 4, 5 |
| spiral rainbow | none | 6, 7 |
| watercolour | 3 with 1, or 1 with 3 | 0 |
| colour wave | 1 with 2, or 2 with 0 | 1, 2, 4, 5 |
| visor | 1 with 2, or 2 with 0 | 0, 4 |
| rain | 1 with 2, or 2 with 0 | 0, 1 |
| type ripple, type gradient, colour shift, colour pulse | 1 with 2, or 2 with 0 | 0 |

Flag 1 means chosen colours and 2 random ones. The speed is 3 to 5. Every layer needs a key, and key codes go up to 123.

## Other limits in files

- A file has at most 4096 bytes. It accepts more without an error, and damages the next file.
- The key action map takes key codes up to 145. Higher ones overwrite other memory.
- A key has one action for each trigger. With two, the last one wins.
- A macro can repeat (see "Key actions" in [formats.md](formats.md)) only up to 16 blocks of eight bytes. In a longer one it sends wrong keys or stops after
  the first round. One that plays once can be longer. When the key is let go, the keys that the macro holds are released. (emulated)
- It loads at most five profiles.
- It takes at most six FlashTap pairs. A seventh overwrites other settings.
- Without a fourth reference after its name, a profile's seventh and eighth byte of the name count as one. If a file with that number exists,
  it can overwrite settings in memory. "Shooters" names file 29554, for example.
- Distances outside 0.2 to 3.8 mm are moved inside, and a release can't be deeper than its press (read).
- At most eight delayed actions run at once (read).

## Talking to it

Byte 1 of an answer is the error of the connection, byte 4 the status of the command.

| What | Error | Status |
|---|---|---|
| Any command without a session, or after its end | 15 | 0 |
| Ending a session without its number in the header and in the data. The session stays | 15 | 0 |
| Opening a file while one is open | 1 | 7 |
| Creating or deleting a file while one is open | 0 | 7 |
| Opening a file that doesn't exist | 0 | 6 |
| Describing, reading, writing or closing without an open file | 0 | 6 |
| Deleting a file that doesn't exist | 0 | 0 |
| Deleting file 15 | 0 | 6 |
| Creating a file when the storage is full | 0 | 6 |
| Reading before describing, or past the end | 0 | 2 |
| Writing a property out of range | 0 | 1, or 15 for brightness |
| Writing a property that is read-only or doesn't exist | 0 | 4 |

- **A file that is open when its session ends blocks every file until the keyboard is unplugged.** A new session and waiting don't help.
- Creating a file that exists gives no error and leaves an empty second one. So create only after status 6.
- **Some numbers open though they are no files.** It looks for a number in memory behind its table of files as well, where a buffer and other
  things are. 28071 always opens, for example. (Real) Writing or deleting such a "file" would change storage at a random place. So write a
  new file only after status 6, and put new files only where every number gives status 6.
- After reading without describing first, that opening of the file is spoiled: describing then gives a length of 65535. Close and open again.
- An unfinished write gives no error. With less than 256 bytes the old contents stay, otherwise whole blocks of 256 bytes are kept. So always
  read back.
- A session ends after 120 ticks of a timer without a command, and mode 2 goes back to 1. A tick is about one or two seconds (read).
- Going back to mode 1 loads the profile at the position in property 110, or the first one when there is none.
- Writing 110 in mode 2 and going back to mode 1 switches the profile, and it still counts after a new order of the list. (Emulated, seen by what a key sends)

| Property | Accepted |
|---|---|
| 1 | 0 to 7 |
| 2, 234 | 0 to 1000 |
| 69, 225, 227, 235, 236, 238, 239, 250, 251, 256 | 0 or 1 |
| 98, 99, 155, 156, 252, 257, 278 | 0 to 2 |
| 229 | 1 to 7 |
| 282 | 0 to 15 |
| 17 to 20, 61, 62, 64, 65 | read-only |

Properties 74 and 110, and the key codes in 254, 255, 259 and 260, are not checked. Neither is anything in a profile's own file of options.

## Controller

All of this was emulated. [formats.md](formats.md#controller) has what is stored. The emulator has no USB, so only a real keyboard could show that Windows
accepts the controller and that the keyboard still works with it on. One did, see "What worked on the real keyboard" in [formats.md](formats.md).

- Property 282 takes 0 to 15. Low bits 3 are accepted, but what they do is not known, so the app never writes them.
- With it on, the keyboard has one more USB interface, so it has to connect again. It stays on after unplugging.
- As an Xbox controller its USB product number is 2b53 instead of 2b31. As a standard gamepad it stays 2b31. (Real for the Xbox controller)
- These steps follow the sensor's signal, which changes most near the bottom, and not the distance. 50 % is at about 3.6 mm with a press distance of 2.0 mm, and at about 3.5 mm with 0.2 mm. 2 mm is only about 14 % then.
  Someone who tried it on a real keyboard noticed that 50 % felt more like 80 % of the way.
- It sends something as a controller only when one of its keys changes, so a profile without such keys sends nothing. How often the computer asks for the other keys stays the same (emulated at 1000 and 8000 Hz).
- While it is off, such a key presses its letter twice at once, by itself and by its action. The report has one bit for each key, so it is typed once and let go.
- Triggers and sticks follow how far a key is pressed, in 255 steps, from its press distance to the bottom. Nothing is sent while the key counts as not pressed.
- So an Xbox controller is the only known way to see how far keys are pressed: six keys at once, one for each trigger and for each direction that doesn't share an axis. Such a key needs the
  shortest press distance and no Rapid Trigger. Near the top one step is up to about 0.3 mm, because the sensor changes less there.
- The app uses a formula of its own for the depth. Compared with the firmware it is off by at most 0.12 mm, and by 0.25 mm for the longest keys.
- **The risk**: if USB fails with the extra interface, the PC can't turn it off again. The reset below does, without a PC. USB worked on the one real keyboard that tried it, so the reset was never needed there.

## Reset with the keyboard's own keys

Corsair's [manual](https://www.corsair.com/ww/en/explorer/gamer/keyboards/clipper-pro-mini-60/) describes it: unplug the keyboard, hold Esc, plug it in, and hold Esc for 2 seconds more. All of this was
emulated, except where it says "read".

- It puts back every setting and file from the factory, so **all profiles are lost**. It turns the controller off. The calibration stays.
- The keyboard looks for Esc before it reads its settings and before it starts USB (read). So it needs only power, and a fault in USB can't get in its way.
- Only Esc may be held. The keyboard checks it for more than a second. Holding it longer changes nothing more (read).
- When it is unplugged during the reset, doing the reset again helps. This was checked at every change of its storage.
- In BIOS mode Esc only leaves that mode. The reset then needs unplugging and Esc a second time. B and S, held while plugging in, turn BIOS mode on.
- **Never hold C, L and R while plugging it in.** That replaces the calibration with standard values.

## When a key counts as pressed

`KeyPressModel` and `KeyPairModel` in the app show what settings do. They were compared with the firmware over random movements (emulated): press distance, release, Rapid Trigger with and
without "continuous", and the three ways of FlashTap. The time that the keyboard needs is left out.

## How far keys are pressed

A command for the factory, number 4, makes the keyboard tell what the sensor of every key says. "Try keys" uses it. (All emulated with 2.0.70, except what is marked. Nothing of it was tried on a real keyboard yet.)

**Its neighbours do damage.** Three other forms of the message that starts it differ in one number only. They overwrite the calibration, and no way back is known. Other messages of the same command write to
the storage or restart the keyboard (read). So `ReadingsGuard` allows four messages, compared byte by byte, and a test tries every other value of every byte. Never add one.

| Message, after the command | What it does |
|---|---|
| `17`, eight zeros, `06 01` | Each key at rest, once |
| `17`, eight zeros, `07 01` | Each key at the calibrated bottom, once |
| `17`, eight zeros, `00 01` | Each key now, again and again |
| `05` | Stops. It loads the profile in use again and lets go of held keys |

They need no session, and have 0 in its place. The rest of each message is zeros.

- The answers come by themselves, six messages for all keys: `00 00 01 04 20`, which kind (`06`, `07` or `00`), then the keys. Each key is what it sends by itself (`fc` for Fn, 0 for no key) and two bytes, the high
  one first. With `06` and `07` a zero follows each. The last byte makes the sum of all of them `55`.
- Depth: (now - rest) / (bottom - rest) is the signal, and `KeyTravel.Millimetres` makes a distance of it. Right to 0.15 mm at nine depths.
- Starting, stopping and unplugging it at any step changed nothing in the storage, and the keys still typed.
- It doesn't stop when its session ends, or when no more commands come. Only another message of this command, or unplugging, ends it.
- Its messages and normal answers use the same buffer, so normal answers get lost while it runs. So the app does nothing else with the keyboard meanwhile. If the app is ended by force, the keyboard
  seems not to answer. The app then listens at the next refresh, and sends the stop when it hears these messages.
- It stops measuring the keys while it sends. That is probably about 7 ms each time (estimated from the code), so typing may be less even meanwhile. The app only does it while its own window is in front.

## Calibration

It has commands to start and to apply a calibration. Those to abort and to reset do nothing, so there is no known way to undo one (read).
Holding C, L and R while plugging in puts standard values in its place, not those from the factory (emulated).

## Possible, but not used by the app

- Actions of a key while Ctrl, Alt or Shift is held. Each key has a slot for them.
- Six FlashTap pairs for each profile.
- A Win lock that also blocks Alt+Tab, Alt+F4 or Shift+Tab, with property 74.
- Only the physical Fn key opens the Fn layer. No other key can be made to do it, and there is no second Fn layer (read).
