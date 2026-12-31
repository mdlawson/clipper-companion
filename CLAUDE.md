# Clipper Companion

A Windows app for the Corsair Clipper Pro Mini 60 keyboard (USB 1b1c:2b31), meant to replace Corsair's Web Hub.
It reads and edits profiles (lighting, key assignments, press distances), saves them to the keyboard, backs up, and opens backups, clipper-profile files and Corsair's .cprofile files (`CorsairProfile`; tried both ways with Web Hub).

Start with `STATUS.md`: what is done, what comes next, and what the owner decided. Keep it true.

The app is its own source of truth: `docs/formats.md` for what is stored, `docs/firmware.md` for limits and answers, `docs/fn-layer.md` for the Fn layer. `docs/ideas.md` has notes on later features and other keyboards. Say there how each fact is known, and change them together with the code. No build, test or feature may depend on Web Hub, another program or files outside the repository.

## Commands

- Core tests: `dotnet test tests/Clipper.Core.Tests` and `dotnet test tests/Clipper.Formats.Tests`
- Build the app: `dotnet build src/Clipper.App`
- Run with a simulated keyboard: `winapp run src/Clipper.App --detach -- --simulate` (also `--simulate=missing`, `--simulate=conflict`, `--simulate=freeze`, `--simulate=switching`, `--simulate=replug` and `--simulate=sixlayers`, and `--theme=light` or `--theme=dark`, and `--tray` to start as Windows would)
- Tests against the real firmware: `dotnet test tests/Clipper.Firmware.Tests` (its README says how). Skipped means not checked: say so, never count them as passed. Never reference Unicorn or that project from anything else.
- UI tests: `tests/ui/ui-tests.ps1 -Sandbox` runs them in Windows Sandbox. Its window stays off the screen, so that the tests with real input leave the owner's mouse alone; `-DesktopIsFree` on this desktop instead. See "Using the desktop" first. The sandbox gets copies of the app's build output and of files that the tests made, never a shared folder. The script closes the sandbox it opened, and refuses to start while another one, or the guided test, is open. Look at every screenshot. Use UI Automation (`invoke`, `set-value`) in them. Only a test of typing or the mouse itself may use real input: mark it `-RealInput`, let it leave everything as it was, and `-NoInput` skips it. Without input the window still opens and takes the focus.

A Stop hook runs the build, the core tests and the format tests. Run the firmware tests yourself. Quit a running copy of the app first: it locks the build output.

## Working with the owner

- Lead with the result, in short plain sentences. Say what was checked and what wasn't.
- Work on `main` in small commits that build and pass the tests, and push them. No force push. No pull request unless asked. Look for private data and firmware in what is new before each push.
- Steps that can be undone need no question. Ask before anything on the real keyboard, on their desktop, or that others can see.
- `CLAUDE.local.md`, which git ignores, has the folders and traps of one PC.

## Using the desktop

The owner may be using this PC. Before anything that opens windows, moves the mouse, takes keyboard focus or otherwise takes over the desktop:

1. Say what it will do and how long it takes.
2. Wait until the owner says they are ready. Silence is not a yes. Only then pass `-DesktopIsFree`.
3. Ask again for each separate session, and group tests so there are few of them. Say when the desktop is free.

A run in Windows Sandbox also opens a window here, and may take the focus for a moment. Tell the owner before it starts. A game in full screen doesn't stop it: on 30 December 2026 the window took the focus for about a second, then stayed behind the game. The window must not be minimised and the PC must stay unlocked.

The sandbox's window is a remote desktop connection, and while it is on the screen it moves this PC's pointer when a program inside moves its own. So `Move-SandboxAway` puts it off the screen, all but a few pixels, and the script stops if that fails. In a full run on 30 December 2026 the pointer was recorded and never jumped during a test with real input. Do the same in anything else that moves the mouse in a sandbox.

Smart App Control can be on inside a new sandbox and block the app, which isn't signed. The owner agreed on 30 December 2026 that the test script turns it off there, in the sandbox that it started itself. Never change it on the PC.

Builds, unit tests and other work that shows nothing on screen can go ahead without asking.

## Hard limits

- Never send a command that is not in `SendPolicy`. Never widen `SendPolicy`, or write to the keyboard, without the owner's explicit decision. Some commands erase files or enter the bootloader, which could brick the keyboard.
- Only `ProtocolChannel` writes to a transport. Only `Clipper.Hid` opens USB, and tests must never reference it.
- Every save needs a `SaveApproval`: a person's yes to exactly one save of exactly that content. In the app only `MainPage.AskAndSaveAsync` makes one, right after the person has seen the changes and pressed the button. The one exception outside the app is the guided test, see there. Never save at a start, a refresh, a profile switch or by itself, and never add another place that approves (a test checks this). Every write passes `SaveGuard`. There is one path for the simulated and the real keyboard, `ProfileSaver`.
- You never save to the real keyboard yourself, and never press its button: only the owner does.
- `docs/formats.md` ("What worked on the real keyboard") says exactly what was tried there. Never claim more than that. Logs of trials belong in `reports/`, which git ignores. Don't delete any that are there.
- Only USB 1b1c:2b31 is supported. Other models need testing by someone who owns one.
- The real keyboard froze several times before the limit of five lighting layers was known (see "Saving a profile"). Read a real keyboard only when the owner asks for it.
- What was never saved on a real keyboard is listed in `UntriedChanges` (now empty), and the app says so before a save. Remove a kind there once the owner has seen it work. Passing tests don't show that it is safe: the simulated keyboard only knows what we worked out or guessed.
- `NewKinds` lists changes that a real keyboard must refuse. It is empty: the owner agreed to switching for games on 31 December 2026, to the order of the profiles and the profile in use on 30 December 2026, and to all others (animated effects on chosen keys, macros, typed text, several actions on one key, the settings outside the profiles, and creating and deleting profiles) on 29 December 2026. A new kind of change goes on it first. `ProfileSaver`, `SettingsSaver` and `ProfileListSaver` check it before opening the keyboard, and only `SimulatedKeyboard` is exempt. `ProtocolChannel` follows the same list. Remove a line there only after the owner agreed to try exactly that kind.
- Never run the app without `--simulate`, or read the real keyboard, unless the owner asked for it.
- Never commit backups, profiles or reports from a real keyboard: they can hold macros. Tests use made-up data.
- Never commit Corsair's firmware, parts of it, disassembly, or answers recorded from it. Write rules in your own words.
- The app's own file formats stay at version 1 and keep opening older files. A change needs a new version number.
- A fresh checkout must build and pass its tests on another PC with only the steps in `README.md`: no paths of one PC, no personal data.
- Backups go to `LocalState\Backups` in the app's own folder (`BackupStore`), never to Documents unless the person picks it. The start of the file name says why it was made. Only automatic ones are removed by the app: all but the newest 20, the oldest, and any that an unfinished save needs. Never touch the older ones in Documents: they can only be copied in. Uninstalling the app deletes its folder.
- No Corsair logos or images. Keep "Not affiliated with Corsair".

## Expected bytes in tests

Tests of what is written (`ActionBytesTests`, `CorsairProfileTests`, `SettingsTests`, `Firmware/Conversation`) have expected results written by hand from `docs/`, with made-up data. Never fill them in from what this app or the firmware gave. A test that only reads back what the app wrote isn't enough for a new format.

## Saving settings

The settings of the whole keyboard (brightness, Win lock, indicator lights, polling rate) and of Game Mode (properties 227 to 260 and file 72) worked on the real keyboard on 29 December 2026.

- `SettingsSaver` writes them. It needs a `SettingsApproval`, which only `MainPage.AskAndSaveSettingsAsync` makes, by the same rules as a `SaveApproval`. `SettingsGuard` allows exactly the writes of one `SettingsPlan`, each once.
- `ProtocolChannel.ForSettings` also refuses a real keyboard while `NewKinds` has any of the kinds that the plan changes.
- The order: file 72 and most properties in mode 2, then Game Mode's polling rate in mode 1 and only while Game Mode is off, then the keyboard's own polling rate. Web Hub writes them in the same modes.
- The keyboard may restart when it gets a new polling rate, so a missing answer there is no fault. The app then waits and reads it again.
- A plan has only what the person changed.
- Calibration is left out on purpose: there is no known undo.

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

## Creating and deleting profiles

Deleting the last profile and creating it again worked on the real keyboard on 29 December 2026. These are the only changes that write file 15, the list of profiles.

- `ProfileListSaver` makes them. It needs a `ListApproval`, which only `MainPage.AskAndChangeListAsync` makes. `ProtocolChannel.ForList` refuses a real keyboard while `NewKinds` has this kind.
- `ListGuard` allows the list to be written once, exactly as planned, and with one profile more or fewer. The order. New: files, profile, check, then the list. Delete: the list first, then the files that nothing else uses.
- Writing the list makes the keyboard load the profile in use by its position. So a profile can be deleted only when the one in use is above it, and deleting never writes property 110.
- While any stored profile has more than five lighting layers, these changes and settings are refused: each makes the keyboard load a profile.
- New profiles get the numbers 30500 to 30509, one to five in all.
- A backup is the way back: open it and copy the profile to a new one.

## Moving profiles and choosing the one in use

`ProfileListSaver` does both, with a `ListApproval` like the changes above. Both (`NewKinds.Order` and
`NewKinds.ActiveProfile`) worked on the real keyboard on 30 December 2026, and in the emulator.

- Choosing writes only property 110, in mode 2, and `SwitchGuard` allows nothing else. The return to mode 1 loads the profile. No stored file changes, so there is
  no backup.
- Moving writes the list once, then property 110 when the place of the profile in use changed, so that the same one stays in use. For a moment the keyboard loads
  the one at the old position. `ListGuard` allows exactly one profile to move.
- Fn+Q, W, E, R and T follow the places in the list.

## Fast backups

The owner found on 30 December 2026 that waiting for a backup before each change isn't needed any more. So the app passes what it read last (`known`) to the
savers, and `BackupReader.ReadChanging` reads again only the list, each profile's own file, the settings and the files of the profile that changes. The file on
disk is as complete as before and is still checked. If another profile's own file or the list differs from what is known, everything in use is read again. Without
`known`, as in the guided test, settings and the list still get a full backup.

## Which profile is in use

`MainWindow` calls `FollowActiveProfileAsync` every 1.5 seconds while the window is in front, never otherwise. It reads property 110 in a session of its own.
After a failure it stops until the next refresh.

When the keyboard was just plugged in, Windows shows it before it answers. So `KeyboardInfo.ReadWhenReady` tries at most six times then, and only then: a refresh tries once, and a
keyboard that stopped responding gets nothing more.

## Switching for games

The person makes a list of programs with a profile for each. While one of them is in front, the keyboard uses its profile. The owner agreed to this on
31 December 2026: a line on the list is the standing yes to its later switches, which need no click. The same day they allowed it on the real keyboard. It worked there.

- `AutoSwitcher` (in `Clipper.Core`) decides and switches. It is the only place that makes a `ListApproval` without a click, only for `ProfileListChange.UseForGame`. That
  has the kinds `ActiveProfile` and `AutomaticSwitching`, and `SwitchGuard` allows nothing but property 110. A test checks who may do this. Never give it any other change.
- Only the Add button of `GamesDialog` adds a line. Deleting a profile in the app removes its lines, because its number can be given to a new profile.
- The rules: a program is known by its full path, or by one that differs only in the numbers of its folders (`GameRules.Find`), because updates move some games, and a profile by the number of its file. The profile from before comes back when something else was in front for
  3 seconds. If the person switched meanwhile, their choice stays. From one game to the next, the profile from before the first is kept for later.
- Each visit is tried once. Nothing is switched during a save or a backup, while another program for the keyboard is found, when a profile has more than five
  lighting layers, or after a failure until the next refresh.
- `MainWindow` looks twice a second which window is in front, also while its own is hidden (`ProgramInFront`). That only asks Windows for the window in front and the file of its process, with the
  least access that gives it. Never put a hook or anything else into another program: games with anti-cheat may take that badly.
- `StartWithWindows` uses the startup task in `Package.appxmanifest`, off until the person turns it on. With the simulated keyboard it is only pretended,
  because Windows starts the app without `--simulate`.

## The guided test

`tools/Clipper.GuidedTest` leads the owner through trying kinds of change on the real keyboard: it saves a set of changes, says what to try, and puts back what was there. `Sessions` has what each start tries:

- `--session=1` (`ProfilePart`): names, keys, tap and hold, macros, typed text, several actions on one key and the like, which worked on the real keyboard.
- `--session=2` (`ProfilePart`, then `SettingsPart`): a macro that repeats while its key is held; then the settings of the keyboard and of Game Mode, each put back before the next, the polling rate last. All of it worked on the real keyboard on 29 December 2026, except the press distance and the animation of Game Mode, which were not in it then.
- `--session=4` (`SettingsPart`): only Game Mode, with those two. They worked on the real keyboard the same day. Its way back writes file 72 exactly as in the backup (`SettingsApproval`'s `gameFile`). `SettingsPlan` allows that only when nothing but the depth where Rapid Trigger starts differs from what the app writes. The app never passes it.
- `--session=3` (`ListPart`): creates and deletes a copy of a profile. With five profiles it deletes the last one and creates it again from the backup, after doing that on a simulated copy (`Rehearsal`). Run on the real keyboard on 29 December 2026. With five profiles it never asks to switch to the one it created.
- `--session=5` (`ProfilePart`): effects on chosen keys. Worked on the real keyboard on 29 December 2026.

Rules:

- Only the owner starts it with `--real-keyboard`. `--simulate` goes through the same questions without a keyboard.
- It is the only place outside the app that makes approvals. Each part has one method for it, `SaveIfApproved`, which shows the changes and needs a typed "yes" for each save, also for putting things back. A test checks this. It uses the public savers, isn't a friend of `Clipper.Core`, and has the same guards and limits as the app. Keep it so.
- On a real keyboard it leaves out every kind that `NewKinds` refuses, and says so. Removing a line there is all it takes to offer that kind.
- Settings are only tried when what was there can be put back exactly. Brightness goes back to what was read at the start, never to a value from an older backup.
- The changed keys are never ones that answer its questions, and what they send must be harmless.
- Its backups, logs and results are in `reports/guided-test`. A `*to-put-back.json` there says that something still has to be put back, and every session does that first: never delete one.
- Tests compile its files except `Program.cs` and `TerminalScreen.cs`, because they must not reference `Clipper.Hid`.

## Two copies of the app

A checkout registers as "Clipper Companion (dev)" (`Package.appxmanifest`), so that trying it never replaces an installed Clipper Companion or its backups. Keep it that way.

`tools/update-app.ps1` installs or updates the other one from the last commit, only when the owner asks. It never uninstalls, never uses `--clean`, and never ends the
app by force, which could cut off a save: `QuitSignal` makes the app quit as from its tray menu. It doesn't start the app, because that reads the real keyboard.

## Layout

- `src/Clipper.Formats`: reads the keyboard's files into profiles, edits them (`ProfileEdits`, `ProfileEditor`), and has the words the app shows for them. No UI and no device access. Check each file's header, report only that part as unreadable, and show unknown codes as unknown: never guess.
  `FnLayer` has the keyboard's own functions with Fn, and the keys that never get a new action there.
- `src/Clipper.Core`: protocol, session, backup, saving, simulated keyboard. No UI and no USB.
- `src/Clipper.Hid`: finds and opens the real keyboard with HidSharp.
- `tools/Clipper.GuidedTest`: the guided test on the real keyboard.
- `tools/make-icon.ps1`: draws the app's icon in every size. Change the drawing there, never the images.
- `src/Clipper.App`: the WinUI 3 app. `EditorViewModel` and its three subclasses are the controls of each view; every change goes through `ProfileViewModel.Change`. Use Microsoft's `winui` plugin skills when changing it.
