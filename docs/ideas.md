# For later: more features and other keyboards

Notes for work that hasn't started. Nothing here was tried on a real keyboard unless it says so. "Emulated" means that the firmware's own code did it in
an emulator, "read" that it was only seen in the code. Limits are in [firmware.md](firmware.md).

## Actions while Ctrl, Alt or Shift is held

Left out on purpose: the PC would still see Ctrl, Alt or Shift.

- An action has flags 4 for Ctrl, 8 for Alt and 10 for Shift (hexadecimal). Bit 3, 4 or 5 in that key's switches must be cleared. (emulated for Ctrl)
- The PC still sees that Ctrl, Alt or Shift is held. With two of them held, the key does its normal action.
- Only the physical Ctrl, Alt and Shift keys open these layers, and only while they still have their own function. Another key that sends Ctrl
  doesn't. (emulated)
- Holding Caps Lock can't open the Fn layer or another one. What works: tap and hold on Caps Lock, or Caps Lock sending F13 and a program on the
  PC that uses F13 as a layer.

## More FlashTap pairs

- A file `76 00`, the number of pairs (2), then for each pair eight bytes: mode, first key, second key, unknown, colour (blue, green, red), unknown.
  Modes are as in property 252. (emulated with two pairs)
- A profile names it in a fourth reference after its name, and property 251 must be on. Whether Web Hub accepts such a profile is not known.
- Game Mode has its own list in file 81. (read)
- At most six. The keyboard doesn't check it, and a seventh pair overwrites other settings.

## A Win lock that blocks more

Property 74 says what is blocked while property 69 is on. Add up: 1 Win keys, 2 Alt+Tab, 4 Alt+F4, 8 Shift+Tab. (emulated, except 4)

## The controller on a real keyboard

Built. Turning it on and off worked there, and so did keys on it. The steps:

1. A way back when USB no longer works with the controller on: found. Plugging it in while Esc is held turns the controller off without a PC, but all profiles are lost. See
   "Reset with the keyboard's own keys" in [firmware.md](firmware.md). Only emulated, so it can still fail on a real one.
2. The maintainer's yes to turning it on and off: given on 2 January 2027.
3. Session 6 of the guided test: a full backup, on with no keys on it, see whether the keyboard still types and Windows shows a controller, off. All keys still type meanwhile, because
   the person has to answer with them. Done on 2 January 2027: all of it worked. At first the app didn't find the keyboard any more, because it has another USB
   product number then. That is fixed.
4. Keys on it, after another yes: given on 2 January 2027. Session 7 of the guided test has one profile with three keys that can be read one by one, and a button. Done the same day: all of it worked.
5. "Try keys" followed a real key through the controller. It worked on 2 January 2027, but setting it up took too many steps. So "Try keys" asks the keyboard itself now, see "How far keys are pressed" in
   [firmware.md](firmware.md), and the controller is a feature of its own.

A curve that follows the distance evenly would be a custom curve with points worked out from `KeyTravel`. None of the keyboard's own curves does that.

The controller could stay on all the time: switching profiles needs no restart. Without controller keys in a profile nothing is sent as a controller.
What isn't known: what games do when they see a controller that is always there, and whether Web Hub finds the keyboard with its other product number.

## Changing the profile from the PC

Property 110 is the position of the profile in use, from 0. Writing it only stores the number: the keyboard loads that profile when it goes from
mode 2 back to mode 1. (emulated) The app does this, and it worked on the real keyboard, see "Moving profiles" in [saving.md](saving.md).

## The colour with Fn held

Property 207 of a profile. While Fn is held, the keys that do something with Fn light up in it and the others go out, says Corsair's manual. Web Hub
sets it with the lighting. It is not one of the five layers.

## Other keyboards

From the table in Corsair's Web Hub (V 1.2.42). None was tried on a real one. The app knows the Vanguard Pro 96, see [vanguard.md](vanguard.md), and must not write to another one until it went through the same checks. All have the USB
vendor number 1b1c and use the same kind of files and commands. Limits can differ, so nothing in `firmware.md` counts for them.

| Model | USB | Press distance | Key action format | Also |
|---|---|---|---|---|
| Clipper Pro Mini 60 | 2b31 | 0.2 to 3.8 mm | 3 | this app's keyboard |
| Vanguard Pro 96, and its GUMA edition | 2b0e, 2b54 | 0 to 4 mm | 3 | screen |
| Vanguard Pro 60 Wireless | 2b30 | 0.1 to 3.5 mm | 3 | wireless, Web Hub allows ten layers |
| MAKR Pro 75, and its hololive edition | 2b1a, 2b5b | 0 to 4 mm | 2 | wireless, screen |
| MAKR 75 | 2b04 | none | 2 | wireless, screen |
| Vanguard 96, 96 Wireless, Air 99 Wireless | 2b0d, 2b0f, 2b21 | none | 2 | screen, two are wireless |
| Galleon 100 SD | 2b0c | none | 2 | Web Hub allows ten layers |
| Skiff 100, Skiff 100 Plus | 2b3d, 2b3e | none | not listed | no profiles, lighting in file 28000 |

What the next model needs: its firmware, its own addresses in an emulator like `VanguardEmulator`, a file like `VanguardPro96.cs` with its limits, and the tests in `VanguardOnFirmwareTests`. Ask the
maintainer before downloading another firmware. The GUMA edition has another USB number, so the app doesn't open it. Its firmware wasn't looked at.

The three Vanguard Pro models are the closest. They also have several actions on one key, Tap Lock and tap and hold.
