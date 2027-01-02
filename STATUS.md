# Status

The app does what Corsair's Web Hub does for this keyboard, apart from calibration and firmware updates. All kinds of changes that it makes on a real keyboard were tried on one real keyboard, a Clipper.
[docs/formats.md](docs/formats.md#what-worked-on-the-real-keyboard) says exactly how much of each.

## Known limits

- The Clipper can only be saved to with firmware 2.0.70, and the Vanguard Pro 96 only with 2.8.171. Other models aren't supported.
- The Vanguard Pro 96 is untested. See [docs/vanguard.md](docs/vanguard.md) for what was checked with its firmware and what it can't do yet.
- At most five colours and effects in a profile, because more can freeze the keyboard. See [docs/saving.md](docs/saving.md).
- No calibration: no way to undo it is known. Web Hub is still needed for it, and for firmware updates.
- Only one FlashTap pair can be edited, although the firmware has room for six.
- A new profile can't be made while the selected one has key actions that the app doesn't know. Select another one first.
- Switching for games: a game whose folder changes with an update, in more than its numbers, has to be added again. Two games whose paths differ only in such numbers count as one, unless both are on
  the list. An older kind of Store app shows as `ApplicationFrameHost`, so it can't be told from others. When the app quits during a game, the keyboard stays on the game's profile.
- Suggested profiles: a program that is already on the list of games changes to the suggested profile without a separate question, but the dialog says so. What a game allows is up to whoever
  makes the suggestion: the app doesn't know.
- The keyboard as a game controller was turned on and off once on a real one, on 2 January 2027, as an Xbox controller with no keys on it and all keys still typing. The other ways were not tried, and the app says so. Four keys on it worked too: two triggers, a stick and a button.
  If USB fails with it on, a reset with Esc should turn it off. That erases all profiles, and was only checked in the emulator. See [docs/ideas.md](docs/ideas.md).
- "Try keys" can follow the keys themselves. The maintainer agreed on 2 January 2027 to try that on a real keyboard, and the result isn't known yet. Not for the Vanguard Pro 96: its firmware was not examined for it.
- There is no installer. `tools/update-app.ps1` installs from a checkout.

## Never checked

- Anything on a real Vanguard Pro 96.
- On a real keyboard: unplugging during a save or a backup, a real clash with Web Hub, how Web Hub shows a profile that the app saved, and reading again by itself after the keyboard was plugged in. The last one works with the simulated keyboard.
- What games make of the controller, its other parts and curves, and the standard gamepad.
- "Try keys" was compared with the firmware, not with a real keyboard. Following the keys themselves was never tried on one: how fast and how steady it is there, and whether typing suffers meanwhile, isn't known.
- Switching for games: games with anti-cheat, whose file Windows may not name, whether a key press is missed during a switch, and how long one takes.
- Suggested profiles: no suggestion was saved to a real keyboard yet. It goes the same way as every other profile.
- Starting with Windows: only the same start with `--tray` was seen.
- High contrast, screen readers, the tray menu, the notification after a backup from it, and the icon outside the window.
- A release build was only built, never run. x86 and ARM64 were never built.

One UI test, "Ctrl+click adds a key", failed once in many runs: its first plain click selected nothing. If it comes back, look for a click that `KeyboardView` loses.

## Plans

- Other keyboards of the same family: each goes through the same checks against its own firmware as the Vanguard Pro 96, and counts as untested until an owner has tried it. See [docs/ideas.md](docs/ideas.md).
- On hold: more FlashTap pairs, a stronger Win lock, a Caps Lock layer.
- Left out on purpose: own actions for keys while Ctrl, Alt or Shift is held, because the PC would still see those.
