# Status and next steps

As of 29 December 2026. Read this at the start of a session and keep it true: change it with the work, and remove what is done.

## Where it stands

The app matches Corsair's Web Hub for this keyboard, apart from calibration and firmware updates, but not everything has been tried:

| Part | Built | Seen on screen | On the real keyboard |
|---|---|---|---|
| Lighting, key assignments, press distances, names | yes | yes | works, see "What worked on the real keyboard" in `docs/formats.md` |
| The view of keys with Fn | yes | yes | one letter with its own action works |
| Macros, typed text, several actions on one key | yes | yes | works |
| Macros that repeat while the key is held | yes | yes | played only once on 29 December. Fixed since, and not tried again |
| Settings of the keyboard and of Game Mode | yes | yes | allowed, not tried yet |
| Creating, copying and deleting profiles | yes | copying and deleting | refused until the owner agrees |
| Corsair's .cprofile files | yes | yes | not needed, but never tried with Web Hub |

The installed app of the owner was updated on 29 December 2026 and has all of this, apart from later fixes. The owner opened it, and it seems to work.

## Next, in this order

1. **UI tests in Windows Sandbox.** The second full run, on 29 December, had 74 passed and 1 failed, in about 13 minutes. All screenshots were looked at.
   "Ctrl+click adds a key" failed: its first plain click, on W, selected nothing. It passed in the first run, and the same click then worked 20 times out
   of 20, 5 of them right after closing an edited backup as in the test. The cause is not known. If it comes back, look for a click that the app loses
   in `KeyboardView`; don't add a retry to the test, which would hide it.
   Tell the owner before a run: the window can take the focus, and they may be playing. It refuses to start while something is full screen.
2. **Guided test 2 again**, on the real keyboard: a macro that repeats while its key is held, then the settings, with the polling rate last. The first run,
   on 29 December, showed that macros, typed text and several actions work, and that the held macro played only once. Why is in `docs/formats.md`; it is
   fixed and repeats in the emulated firmware. The run ended before the settings, and the next start put the profile back. Waiting for the owner to run
   `dotnet run --project tools/Clipper.GuidedTest -- --real-keyboard --session=2`. Only the owner starts it.
   What works leaves `UntriedChanges`, which has the settings too (`Find(SettingsPlan)`). `SettingsPanel.xaml` has notices of its own. Game Mode's press distance is not in the test, because the value on the keyboard can't be
   put back exactly. The installed app still stores held macros the old way, until it is updated.
3. **Guided test 3**: deleting and creating a profile. It has the most risk and needs its own yes. A deleted profile exists only in the backup until it is
   made again, with new file numbers.
4. **.cprofile files**: open one from Web Hub in the app, and one from the app in Web Hub.
5. **Update the installed app** again only when the owner asks. The backups are in the app's own folder, and uninstalling deletes them, so copy that folder first.
6. **After that: animated effects on chosen keys**, mixed with painted keys, with a count of the five layers. Then maybe layers for Ctrl, Alt and Shift.
   See `docs/ideas.md`.

## Open decisions, for the owner

- **Calibration.** The owner asked for it at first. It is left out because no undo is known, and the recommendation is to keep it out. That means Web Hub is still needed for it.
- **Going public.** The repository is private. Before it is published: the owner's yes, a check of files and history for private data, and Unicorn's licence.
  Unicorn is GPL 2 and this project MIT. Only `tests/Clipper.Firmware.Tests` uses it.
- **Other keyboards.** Suggested: only view them until someone who owns one has tested. See `docs/ideas.md`.

## Never checked

Unplugging during use, sleep of the PC, a real clash with Web Hub, how Web Hub shows a profile that the app saved, high contrast, screen readers, the tray menu
and the notification after a backup from it, a release build, an installer. The icon is a placeholder.

## What the owner has decided

- The goal is a native Windows app that replaces Corsair's web app for owners of this keyboard, maybe later for similar ones. C# with WinUI, following Microsoft's
  practices and skills for WinUI. Open source seems fine to them.
- First match Web Hub, with the extra lighting control there already is. On hold: more FlashTap pairs, a stronger Win lock and a Caps Lock layer.
- Everything needed to build and test is in this repository, and anyone can set it up from a checkout. The app doesn't rely on the earlier web page.
- Firmware comes from Corsair when the tests run. Nothing recorded from it is committed. The emulator is used from C#, without Python, with version 2.1.0 of
  Unicorn's package: 2.1.2, 2.1.3 and the preview of 2.1.4 have no Windows files.
- Backups stay out of Documents, and the number of automatic ones is limited.
- In a guided test the program makes the changes, and the owner only presses keys and answers.
- UI tests should run in the background, not on their desktop.
