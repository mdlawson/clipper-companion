# Tombo

A Windows app for the Corsair Clipper Pro Mini 60 keyboard (USB 1b1c:2b31) that replaces Corsair's Web Hub. It also knows the Vanguard Pro 96 (1b1c:2b0e), which nobody has tried it on yet. It reads and edits profiles, saves them to
the keyboard, and makes backups. These are the rules for changing it. They hold for people as well, and `CONTRIBUTING.md` says how to start.

Read what belongs to your change, and change it together with the code:

- `STATUS.md`: known limits, and what was never checked
- `docs/saving.md`: how and in which order the app writes, and why
- `docs/formats.md`: what the keyboard stores. `docs/firmware.md`: its limits and answers. `docs/fn-layer.md`: the Fn layer. Say how each fact is known
- `docs/vanguard.md`: what is different on the Vanguard Pro 96
- `docs/ideas.md`: notes on later features and other keyboards

`CLAUDE.local.md`, if there is one, has the notes about one PC. Git ignores it.

## Commands

- Tests: `dotnet test` on `tests/Tombo.Formats.Tests`, `tests/Tombo.Core.Tests` and `tests/Tombo.ViewModels.Tests`
- Build the app: `dotnet build src/Tombo.App`. Quit a running copy of it first, because it locks the build output.
- Run it with a simulated keyboard: `winapp run src/Tombo.App --detach -- --simulate`. `README.md` has the other options.
- Tests against the real firmware: `dotnet test tests/Tombo.Firmware.Tests`. Skipped means not checked: never count them as passed.
- UI tests: `tests/ui/ui-tests.ps1 -Sandbox`, or `-DesktopIsFree` on this desktop. Look at every screenshot. GitHub runs them after each push to `main`, in a workflow of their own.

For Claude, a Stop hook runs the build and the first three kinds of tests. Run the firmware tests yourself.

## Never damage a keyboard

Some commands erase files or start the bootloader, which could make a keyboard useless.

- Never send a command that is not in `SendPolicy`. Never widen `SendPolicy` without the maintainer's explicit decision.
- Only `ProtocolChannel` writes to a transport. Only `Tombo.Hid` opens USB, and tests must never reference it.
- Every save needs an approval: a person's yes to exactly one save of exactly that content. In the app only `MainPage` makes them, right after the person has
  seen the changes and pressed the button. A suggested profile (`tombo open`) goes the same way. Never save at a start, a refresh, a profile switch or by itself, and never add another place that approves (a
  test checks this). There are two exceptions: the guided test, see below, and `AutoSwitcher`, which only chooses the profile in use, and only for programs
  on the person's own list. Never give it any other change.
- Every write passes a guard (`SaveGuard`, `SettingsGuard`, `ListGuard`, `SwitchGuard`) that allows only what was planned. The simulated and the real
  keyboard get the same path.
- At most five lighting layers. Six froze real keyboards. Property 3 may only be 1 or 2, because other values are bootloaders. Never try out either limit.
- A new kind of change goes on `NewKinds` first, which a real keyboard then refuses. Remove it there only after somebody who has the keyboard agreed to try
  exactly that kind. What was never saved on one is listed in `UntriedChanges`, and the app says so before a save. Passing tests don't show that it is
  safe: the simulated keyboard only knows what was worked out or guessed.
- `docs/formats.md` ("What worked on the real keyboard") says exactly what was tried. Never claim more.
- A model is supported only with the exact firmware it was checked against: the Clipper (1b1c:2b31) with 2.0.70, which was tried on a real one, and the Vanguard Pro 96 (1b1c:2b0e) with 2.8.171,
  which wasn't. Any other version can only be read and backed up.
- A further model goes through the same checks first: its limits come from its own firmware, not from Web Hub, and the app's own saves run against it, with the power cut at every step
  (`VanguardOnFirmwareTests`). It can't be saved to before they pass. Then it counts as untested (`IsTried = false`, and in `README.md`) until an owner confirms it.
- An untested model gets its warning before every save, and a complete backup before the first one. The warning says that the checks can miss a freeze and that no recovery is promised. Keep both.
- Calibration is left out on purpose: no way to undo it is known.
- Following how far keys are pressed uses a command whose other forms overwrite the calibration. `ReadingsGuard` allows exactly four messages of it, by the maintainer's decision. Never add one. Only "Try keys" starts it,
  after the person chose it there, and it always ends with the message to stop.
- Never put a hook or anything else into another program: games with anti-cheat may take that badly.

If you are Claude or another agent: never save to a real keyboard, never press its button and never type the "yes" of the guided test. Only a person does.
Never press anything in the dialog of a suggested profile either, except in the UI tests.
Never run the app without `--simulate`, or read a real keyboard, unless you were asked to.

## Private and foreign data

- Never commit backups, profiles, reports or logs from a real keyboard: they can hold macros and typed text. Tests use made-up data.
- Never commit Corsair's firmware, parts of it, disassembly, or answers recorded from it. Write rules in your own words.
- No Corsair logos or images. Keep "Not affiliated with Corsair".
- Unicorn is under the GPL 2. Never reference it, or `Tombo.Firmware.Tests`, from anything else.
- A fresh checkout must build and pass its tests on another PC with only the steps in `README.md`: no paths of one PC, no personal data, and nothing that
  needs Web Hub or another program.

## Tests

- Tests of what is written (`ActionBytesTests`, `CorsairProfileTests`, `SettingsTests`, `Firmware/Conversation`) have expected bytes written by hand from `docs/`,
  with made-up data. Never fill them in from what this app or the firmware gave. Reading back what the app wrote isn't enough for a new format.
- Core tests fail every request of a save in every way. `SimulatedKeyboard.ReturnsWithMissingFiles` and `LoadsOfTooManyLayers` must stay 0.
- `Tombo.ViewModels.Tests` uses the view models as the app does, with the simulated keyboard. `ASaveStaysFast` counts requests, so that saves don't get slower.
- UI tests use UI Automation (`invoke`, `set-value`). Only a test of typing or the mouse itself may use real input: mark it `-RealInput`, and let it leave
  everything as it was. Don't hide a failure with a retry.
- UI tests open windows and take the focus. Say what will happen, and wait until whoever uses the PC is ready, before a run on a desktop. Tell them before a run in the sandbox too.
- The script turns Smart App Control off inside the sandbox that it started. Never change it on a PC. A program inside a sandbox can move this PC's
  pointer while its window is on the screen, so the script moves it off. Do the same in anything else that moves the mouse in one.

## The guided test

`tools/Tombo.GuidedTest` leads a person through trying kinds of change on a real keyboard: it saves a set of changes, says what to try, and puts back what was there.
`Sessions` has what each start tries.

- Only a person starts it with `--real-keyboard`. `--simulate` goes through the same questions without a keyboard.
- Each of its parts has one method that makes approvals, `SaveIfApproved`. It shows the changes and needs a typed "yes" for each save, also for putting things
  back (a test checks this). It uses the public savers, with the same guards and limits as the app. Keep it so.
- It leaves out every kind that `NewKinds` refuses, and says so. Settings are only tried when what was there can be put back exactly.
- The changed keys are never ones that answer its questions, and what they send must be harmless.
- Its backups and results are in `reports/guided-test`. A `*to-put-back.json` there means that something still has to be put back, and every session does that
  first: never delete one.

## Files and backups

- The app's own file formats stay at version 1 and keep opening older files. A change needs a new version number.
  Files from before the app was called Tombo say `clipper-` instead of `tombo-`. They must keep opening (`FileFormats`, `OldNamesTests`).
- Backups go to `LocalState\Backups` in the app's own folder (`BackupStore`), never to Documents unless the person picks it. The app itself only removes automatic
  ones: all but the newest 20, the oldest, and any that an unfinished save needs. Uninstalling the app deletes its folder.
- A checkout registers as "Tombo (dev)" with its own backups, so that trying it never replaces an installed copy. Keep it so. `tools/update-app.ps1` installs or
  updates the other one from the last commit. It never uninstalls, never uses `--clean`, and never ends the app by force, which could cut off a save.

## Layout

- `src/Tombo.Formats`: reads the keyboard's files into profiles, edits them, and has the words the app shows for them. No UI and no device access. Check each
  file's header, report only that part as unreadable, and show unknown codes as unknown: never guess.
- `src/Tombo.Core`: protocol, sessions, backups, saving, the simulated keyboard. No UI and no USB.
- `src/Tombo.Hid`: finds and opens the real keyboard.
- `src/Tombo.Cli`: `tombo`, the command line tool for profile files. It never references `Tombo.Hid` or the view models, and only hands the app a path. Its help is the only
  guide that agents get: change it together with the format, and keep its examples working (tests check them).
- `src/Tombo.ViewModels`: what the window shows and does, without WinUI. `MainViewModel` ties it together. Every change of a profile goes through `ProfileViewModel.Change`.
- `src/Tombo.App`: the WinUI 3 app: windows, dialogs, the tray icon, and what needs Windows itself. For Claude: use Microsoft's `winui` plugin skills when changing it.
- `tools`: the guided test, the script that installs the app, and `make-icon.ps1`, which draws the icon in every size. Change the drawing there, never the images.

## Working here

- Small commits that build and pass the tests. No force push. Look for private data and firmware in what is new before each push.
- Write plainly, in the app and in the documents: short sentences, the result first. Say what was checked and what wasn't.
