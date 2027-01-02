# How the app writes to the keyboard

Why it does so in this way, and what must stay as it is. What is stored is in [formats.md](formats.md), and what the firmware does in [firmware.md](firmware.md).
"The trials" were made on one real keyboard in December 2026. [formats.md](formats.md#what-worked-on-the-real-keyboard) says exactly what was tried.
This is about the Clipper. The Vanguard Pro 96 is saved to in the same way and order, with the limits in [vanguard.md](vanguard.md). Backups and marks of unfinished saves are kept apart for each model.

## Saving a profile

The cause of the freezes was found by running the firmware in an emulator. It has six slots for lighting layers, but clears only five when it loads a profile. The first of six layers keeps running on memory that is used again, and can crash the keyboard at the next save or profile change. On the real keyboard, five still colours and three sets of five animated effects did not freeze it. So:

- At most five lighting layers (`LightingLimits.MaxLayers`), still or animated, in any mix. `ProfileEditor.Apply`, `ProfileEdits.ToFile`, `SaveRun` and `SaveGuard` refuse more.
- Profiles, backups and files with six layers still open and show unchanged.
- `KeyLights` is how the app edits lighting: one colour or effect for each key, so its layers never share a key. In stored layers that do, the first one shows.
- When any stored profile has more than five, a save can freeze the keyboard whatever it writes. `SaveRun` then needs `isFreezeAccepted`, which the app passes only after its warning. Afterwards the app asks to unplug the keyboard, which clears the leftover layer.
- While the profile in use has more than five, no other profile can be saved, because the end of every save makes the keyboard load the profile in use. If saving that profile itself fails, the old one with six layers is loaded again. That can't be avoided.
- A save never writes file 15, because it isn't needed, and `SaveGuard` refuses it. Only creating or deleting a profile does, see below.
- The order below worked in the trials. It is only in `SaveRun.Execute` and `SaveRun.Write`, so that it is easy to change.

The order:

1. Before mode 2: no other program found (`OtherPrograms`); a checked backup for every save (every file on the keyboard the first time, after a save that was cut off, or when unknown files are in the chosen bank; otherwise the profiles, their files and the settings, see "Fast backups"); firmware 2.0.70 and normal mode (`SavePrecautions.RequireKnownState`); the list and the profile still hold what was edited; find other profiles' files; pick a free bank of 100 in 29500 to 30499; check the free space (property 62, about 4 KB per file, 1 MiB in all; refuse when the answer is missing or odd); check the stored layers as above; mark the save as unfinished on disk.
2. Property 3 = 2, once.
3. New files, each read back. This app's own files that only this profile uses and that keep their contents stay where they are (`ReusableFiles`), unless too few banks would stay free. Then the profile file, only if it still holds what was read. Then compare the whole profile.
4. Delete the profile's old files, own ids only and never another profile's, then leftovers in the new bank. If file 15 changed meanwhile, delete nothing.
5. Unbind, property 3 = 1 (one retry), wait 400 ms. This is meant to make the keyboard load the profile.

- What takes time, from logs of real saves: about 2 ms for each request, 400 ms for each file written and 150 ms for each one deleted. `ASaveStaysFast` counts them.
- Property 3 may only be 1 or 2: other values are bootloaders. Many more lighting layers than five once forced a factory reset. Don't probe either limit.
- `ProtocolChannel` allows 4 seconds for a send and 1.5 for its answer. After a send that never finishes, or two missing answers in a row (one while saving), the keyboard counts as frozen and gets nothing more.
- A failed save repairs nothing by itself. `UnfinishedSaves` remembers it, and the app offers the version from the backup, which needs its own yes. Only a save that worked settles an earlier one that was cut off.
- The app logs the last ten real saves (requests and statuses, never contents) in its `LocalState\SaveLogs`.
- Rules found in the firmware (`docs/firmware.md`), all enforced in the core and copied by the simulated keyboard:
  - To end a session, its number must be in the header and in the data. Otherwise the keyboard answers error 15 and keeps the session, so error 15 there is a fault.
  - A file still open when a session ends blocks every file until the keyboard is unplugged (status 7 on open). `KeyboardSession.End` closes it first, unless an answer went missing on a connection for real saving.
  - Only status 6 on open means that a file is missing. Create a file only then, or there will be an empty second one.
  - A file longer than 4096 bytes is accepted and damages the next one. An unfinished write gives no error, so always read back.
  - When a profile has no fourth reference after its name, bytes 7 and 8 of the name count as a file number (`FileReferences.NameAsFileId`). No real profile seen so far has that reference. Never write a file with the number in any profile's name.
  - The keyboard leaves out a lighting layer with settings it doesn't accept, without an error. `LightingLimits.LayerProblem` has the combinations, and `ProfileEditor` refuses to make others. A stored layer that breaks them stays as it is until the lighting is changed.
  - A key has one action per trigger, and key codes in the action map go up to 145.
  - A macro repeats because of the last byte of its file, and option 40 stops it when the key is let go. Always write both or neither. At most 16 blocks can repeat.
  - Reading a file needs a describe first (else status 2). Deleting a missing file gives no error. Creating one on a full keyboard gives status 6. An unfinished write of under 256 bytes keeps the old contents.
  - Other limits: at most 6 FlashTap pairs (it edits one), brightness 0 to 1000, polling rate 0 to 7 (this app uses 1 to 7).
- After an interrupted save, the backup named in `UnfinishedSaves` is the original, not what the keyboard holds.
- The tests fail every request of a save in every way, and `SimulatedKeyboard.ReturnsWithMissingFiles` must stay 0. So must `LoadsOfTooManyLayers` for every save the app makes. The simulated keyboard has the firmware's six slots and clears five. It freezes when the leftover layer has no colours of its own and the new first layer has some.

## Saving settings

The settings of the whole keyboard (brightness, Win lock, indicator lights, polling rate) and of Game Mode (properties 227 to 260 and file 72) worked in the trials.

- `SettingsSaver` writes them. It needs a `SettingsApproval`, which only `MainPage.AskAndSaveSettingsAsync` makes, by the same rules as a `SaveApproval`. `SettingsGuard` allows exactly the writes of one `SettingsPlan`, each once.
- `ProtocolChannel.ForSettings` also refuses a real keyboard while `NewKinds` has any of the kinds that the plan changes.
- The order: file 72 and most properties in mode 2, then Game Mode's polling rate in mode 1 and only while Game Mode is off, then the keyboard's own polling rate. Web Hub writes them in the same modes.
- Whether the keyboard is a controller is written last, in mode 1, and never together with a polling rate. A real keyboard may get it since 2 January 2027, and got it once in a guided test. See [ideas.md](ideas.md).
- The keyboard may restart when it gets a new polling rate or becomes a controller, so a missing answer there is no fault. The app then waits and reads it again.
- A plan has only what the person changed.
- Calibration is left out on purpose: there is no known undo.

## Creating and deleting profiles

Both worked in the trials. These are the only changes that write file 15, the list of profiles.

- `ProfileListSaver` makes them. It needs a `ListApproval`, which only `MainPage.AskAndChangeListAsync` makes. `ProtocolChannel.ForList` refuses a real keyboard while `NewKinds` has this kind.
- `ListGuard` allows the list to be written once, exactly as planned, and with one profile more or fewer. The order. New: files, profile, check, then the list. Delete: the list first, then the files that nothing else uses.
- Writing the list makes the keyboard load the profile in use by its position. So a profile can be deleted only when the one in use is above it, and deleting never writes property 110.
- While any stored profile has more than five lighting layers, these changes and settings are refused: each makes the keyboard load a profile.
- New profiles get the numbers 30500 to 30509, one to five in all.
- A backup is the way back: open it and copy the profile to a new one.

## Moving profiles and choosing the one in use

`ProfileListSaver` does both, with a `ListApproval` like the changes above. Both worked in the trials and in the emulator.

- Choosing writes only property 110, in mode 2, and `SwitchGuard` allows nothing else. The return to mode 1 loads the profile. No stored file changes, so there is
  no backup.
- Moving writes the list once, then property 110 when the place of the profile in use changed, so that the same one stays in use. For a moment the keyboard loads
  the one at the old position. `ListGuard` allows exactly one profile to move.
- Fn+Q, W, E, R and T follow the places in the list.

## Fast backups

Reading everything again before each change made the app slow. So it passes what it read last (`known`) to the
savers, and `BackupReader.ReadChanging` reads again only the list, each profile's own file, the settings and the files of the profile that changes. The file on
disk is as complete as before and is still checked. If another profile's own file or the list differs from what is known, everything in use is read again. Without
`known`, as in the guided test, settings and the list still get a full backup.

## Which profile is in use

`MainWindow` calls `FollowActiveProfileAsync` every 1.5 seconds while the window is in front, never otherwise. It reads property 110 in a session of its own.
After a failure it stops until the next refresh.

When the keyboard was just plugged in, Windows shows it before it answers. So `KeyboardInfo.ReadWhenReady` tries at most six times then, and only then: a refresh tries once, and a
keyboard that stopped responding gets nothing more.

## Suggested profiles

`tombo open`, the command line tool, checks a profile file and asks Windows to start the app with `--suggest="<file>"`, or passes that to the copy that runs. The tool has no
USB code, and the app takes nothing but the path: it reads and checks the file itself.

- `SuggestionDialog` shows the note, its sources, what changes, what macros and typed text say in full, and the programs. The person chooses where it goes.
- For a profile that is there, Continue only fills the editor, and Undo takes it back. The save is the usual one. For a new profile, the usual question about a new
  profile follows. So there is no new place that approves a save. Never let a file, or the tool, skip one of these steps.
- The chosen programs go on the list of games after Continue, or once the new profile was created.

## Switching for games

The person makes a list of programs with a profile for each. While one of them is in front, the keyboard uses its profile. A line on that list is the person's
standing yes to its later switches, which need no click. This worked on the real keyboard.

- `AutoSwitcher` (in `Tombo.Core`) decides and switches. It is the only place that makes a `ListApproval` without a click, only for `ProfileListChange.UseForGame`. That
  has the kinds `ActiveProfile` and `AutomaticSwitching`, and `SwitchGuard` allows nothing but property 110. A test checks who may do this. Never give it any other change.
- Only the Add button of `GamesDialog` adds a line, and the programs that the person leaves chosen in `SuggestionDialog`, see below. Deleting a profile in the app removes its lines, because its number can be given to a new profile.
- The rules: a program is known by its full path, or by one that differs only in the numbers of its folders (`GameRules.Find`), because updates move some games, and a profile by the number of its file. The profile from before comes back when something else was in front for
  3 seconds. If the person switched meanwhile, their choice stays. From one game to the next, the profile from before the first is kept for later.
- Each visit is tried once. Nothing is switched during a save or a backup, while another program for the keyboard is found, when a profile has more than five
  lighting layers, or after a failure until the next refresh.
- `MainWindow` looks twice a second which window is in front, also while its own is hidden (`ProgramInFront`). That only asks Windows for the window in front and the file of its process, with the
  least access that gives it. Never put a hook or anything else into another program: games with anti-cheat may take that badly.
- `StartWithWindows` uses the startup task in `Package.appxmanifest`, off until the person turns it on. With the simulated keyboard it is only pretended,
  because Windows starts the app without `--simulate`.
