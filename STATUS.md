# Status and next steps

As of 31 December 2026. Read this at the start of a session and keep it true: change it with the work, and remove what is done.

## Where it stands

The app matches Corsair's Web Hub for this keyboard, apart from calibration and firmware updates, but not everything has been tried:

| Part | Built | Seen on screen | On the real keyboard |
|---|---|---|---|
| Lighting, key assignments, press distances, names | yes | yes | works, see "What worked on the real keyboard" in `docs/formats.md` |
| Animated effects on chosen keys, mixed with colours | yes | yes | works |
| The view of keys with Fn | yes | yes | one letter with its own action works |
| Macros, typed text, several actions on one key | yes | yes | works |
| Macros that repeat while the key is held | yes | yes | works |
| Settings of the keyboard and of Game Mode | yes | yes | works |
| Creating, copying and deleting profiles | yes | copying and deleting | all work |
| Choosing the profile in use, moving profiles, "Active" that follows the keyboard | yes | yes | works |
| Backups that no longer read everything again | yes | yes | moving a profile makes one and worked. How much time it saves was not measured |
| Switching profiles for games, start with Windows | yes | yes | switching works. Starting with Windows was not tried |
| Corsair's .cprofile files | yes | yes | not needed. Files open correctly both ways between the app and Web Hub |

The installed app of the owner was updated on 31 December 2026 with `tools/update-app.ps1`, to commit `7cb0bc5`, and has all of this. Its backups are unchanged. The owner switched and moved profiles with the version before.
Macros that repeat and were saved with the version before play once until they are saved again. Update it only when the owner asks. That the app quits when the script asks, and asks about unsaved changes first, was seen with the simulated keyboard.

UI tests in Windows Sandbox on 31 December 2026: the last full run passed all 89, and all screenshots were looked at. In an earlier run,
"Ctrl+click adds a key" failed once: its first plain click, on W, selected nothing. The cause is not known. If it comes back, look for a click that the app
loses in `KeyboardView`; don't add a retry to the test, which would hide it. Tell the owner before a run: the window can take the focus, and they may be playing.

## Next

Switching for games worked on the real keyboard on 31 December 2026. Still to find out: whether it finds a game after an update moved it, a game with anti-cheat (whose file Windows may not name), whether a key press is missed during a switch, how long one takes,
   and starting with Windows, which was never seen: neither the setting in Windows nor the start at sign-in, only the same start with `--tray`.

Known limits: a game whose folder changes with an update in more than its numbers has to be added again. Two games whose paths differ only in such numbers count as one
unless both are on the list. An older kind of Store app shows as
`ApplicationFrameHost`, so it can't be told from others.
When the app quits during a game, the keyboard stays on the profile of the game.

## Open decisions, for the owner

- **Calibration.** The owner asked for it at first. It is left out because no undo is known, and the recommendation is to keep it out. That means Web Hub is still needed for it.
- **Going public.** The repository is private. Before it is published: the owner's yes, a check of files and history for private data, and Unicorn's licence.
  Unicorn is GPL 2 and this project MIT. Only `tests/Clipper.Firmware.Tests` uses it.
- **Other keyboards.** Suggested: only view them until someone who owns one has tested. See `docs/ideas.md`.

The owner found on 31 December 2026 that the app works after the PC slept, but showed "did not reply" after the keyboard was plugged in again, until a refresh. It now
tries for some seconds (`KeyboardInfo.ReadWhenReady`). That worked with the simulated keyboard, and wasn't tried on the real one yet.

## Never checked

Unplugging during a save or a backup, a real clash with Web Hub, how Web Hub shows a profile that the app saved, high contrast, screen readers, the tray menu
and the notification after a backup from it, a release build, an installer. The new icon was only seen in the window, not in the tray, the taskbar or the Start menu.

## What the owner has decided

- The goal is a native Windows app that replaces Corsair's web app for owners of this keyboard, maybe later for similar ones. C# with WinUI, following Microsoft's
  practices and skills for WinUI. Open source seems fine to them.
- First match Web Hub, with the extra lighting control there already is. On hold: more FlashTap pairs, a stronger Win lock and a Caps Lock layer.
- No actions of their own for keys while Ctrl, Alt or Shift is held (29 December 2026): the PC would still see Ctrl, Alt or Shift.
- Everything needed to build and test is in this repository, and anyone can set it up from a checkout. The app doesn't rely on the earlier web page.
- Firmware comes from Corsair when the tests run. Nothing recorded from it is committed. The emulator is used from C#, without Python, with version 2.1.0 of
  Unicorn's package: 2.1.2, 2.1.3 and the preview of 2.1.4 have no Windows files.
- Backups stay out of Documents, and the number of automatic ones is limited.
- In a guided test the program makes the changes, and the owner only presses keys and answers.
- UI tests should run in the background, not on their desktop.
