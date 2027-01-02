# Tombo

An unofficial Windows app for Corsair Hall effect keyboards, made for the Clipper Pro Mini 60 (USB 1b1c:2b31). It changes the keyboard's profiles without Corsair's Web
Hub: a colour for every key, effects, key assignments, tap and hold, press distances, Rapid Trigger and FlashTap. It also makes backups.
"Try keys" shows what other press distances, Rapid Trigger and FlashTap would do with a moving key, before you change anything.
It also knows the larger Vanguard Pro 96, but that is untested, see below.

![The app with a colour for each key](docs/images/lighting.png)

Not affiliated with Corsair. Tombo is Japanese for dragonfly.

> **Use it at your own risk.** The app writes to the keyboard's memory, in a way that was worked out without Corsair's help. It was only tried on one keyboard, a Clipper with firmware 2.0.70,
> and it saves to no other firmware of it. It shows what will change and asks before each save, and makes a backup first. Still, a save could go wrong, and there is [no warranty](LICENSE).
> [STATUS.md](STATUS.md) says what was never checked.

## Keyboards

| Keyboard | USB | Firmware | State |
|---|---|---|---|
| Clipper Pro Mini 60 | 1b1c:2b31 | 2.0.70 | Tried on one real keyboard |
| Vanguard Pro 96 | 1b1c:2b0e | 2.8.171 | **Untested.** Checked against its firmware only, never on a real keyboard |

The app reads and backs up these keyboards with any firmware, and saves only to the version in the table.

For the Vanguard, its firmware ran on a PC in an emulator, and the app's saves were tested there, also with the power cut at every step. That leaves out the real storage chip, USB and
timing, so a fault that freezes the keyboard could have been missed, and nobody can promise that a frozen one can be brought back. The app says so before each save.
[docs/vanguard.md](docs/vanguard.md) has the details. If you try it, please tell how it went, also when it worked.

## What you need

- Windows 11, or Windows 10 version 1809 or later. It was built on Windows 11 x64 only.
- [.NET SDK 10](https://dotnet.microsoft.com/download), at least the version in `global.json`.
- To run the app: [WinApp CLI](https://github.com/microsoft/winappcli) 0.9 (`winget install Microsoft.WinAppCli`) and Developer Mode (Settings,
  System, Advanced). The app is registered from the build folder, so it needs no certificate.

No keyboard is needed.

## Build and test

In PowerShell, from this folder:

```powershell
dotnet build src/Tombo.App
dotnet test tests/Tombo.Formats.Tests
dotnet test tests/Tombo.Core.Tests
dotnet test tests/Tombo.ViewModels.Tests
```

NuGet gets the packages the first time, in the versions of the `packages.lock.json` files. `dotnet test tests/Tombo.Firmware.Tests` also runs
the firmware of both keyboards in an emulator. It [downloads that from Corsair](tests/Tombo.Firmware.Tests/README.md) the first time.

## Run

With a simulated keyboard:

```powershell
winapp run src/Tombo.App --detach -- --simulate
```

`--simulate=missing`, `conflict`, `freeze` or `sixlayers` show what the app does when something is wrong, and `vanguard` shows a Vanguard Pro 96. With `switching` and `replug`, somebody
switches the profile with the keys, or unplugs the keyboard and plugs it in again, 8 seconds after the start. `--theme=light` and `--theme=dark` choose the colours. The app is called "Tombo (dev)" and has its own backups, so it never replaces an installed version. Without `--simulate` it reads the real keyboard. It only writes when you press a button and confirm, apart from switching profiles for the games on your own list.

`tests/ui/ui-tests.ps1 -DesktopIsFree` tests the window with the simulated keyboard. It takes over the mouse and the keyboard for about 15 minutes.
With `-Sandbox` instead, it runs in Windows Sandbox. That has to be turned on in Windows and opened once from the Start menu, and its window must not be minimised. The script moves that window off the screen, because otherwise some tests would move your own mouse pointer. The script turns off Smart App Control inside that sandbox only, because it would block the app. GitHub also runs these tests after each push to `main`, and keeps the screenshots for a week.

## Let an agent suggest a profile

The installed app adds a command, `tombo`, for AI agents and people who like files. It describes, checks and opens profile files, and its help has everything an
agent needs: the format, all names and limits, and how to research a game. So this is enough to ask for:

> Run `tombo --help`, then make me a keyboard profile for (your game).

The agent can't save anything with it. The app shows the suggestion with its reasons and sources, and you decide. A file can also name the programs that the profile is for,
and the app then offers to switch to it while you play. From a checkout, the command is `tombo-dev` once the app was run, or `dotnet run --project src/Tombo.Cli -- --help`.

Check yourself whether your game allows what was suggested. Some forbid macros or FlashTap.

## Install or update

`powershell -ExecutionPolicy Bypass -File tools/update-app.ps1` builds the last commit and installs it as Tombo, or updates it. It asks a running
copy to quit first, which finishes a save and asks about unsaved changes. Backups stay. The app runs from `AppPackages/Tombo`, so keep that folder.

## Guided test on a real keyboard

`dotnet run --project tools/Tombo.GuidedTest -- --simulate` shows how it goes without a keyboard. With `--real-keyboard` it changes one profile
of your keyboard, asks you to try some keys, and puts the profile back. It asks before every save. The other sessions follow the same steps: `--session=2` (macros and settings),
`--session=3` (creating and deleting a profile), `--session=4` (Game Mode), `--session=5` (effects on chosen keys),
`--session=6` (turning the game controller on and off) and `--session=7` (keys on the controller). Read what sessions 6 and 7 say first: if USB fails then, the way back erases all profiles.

## More

- [docs/formats.md](docs/formats.md): the files on the keyboard, and how each fact is known
- [docs/firmware.md](docs/firmware.md): limits and answers of the firmware
- [docs/fn-layer.md](docs/fn-layer.md): what keys do with Fn
- [docs/vanguard.md](docs/vanguard.md): what is different on the Vanguard Pro 96
- [docs/ideas.md](docs/ideas.md): notes on later features and other keyboards
- [docs/saving.md](docs/saving.md): how the app writes to the keyboard, and why
- [STATUS.md](STATUS.md): known limits, what was never checked, and plans
- [CONTRIBUTING.md](CONTRIBUTING.md): how to help, and [CLAUDE.md](CLAUDE.md), the rules for changing the code. You don't need Claude for anything here
- [SECURITY.md](SECURITY.md): how to report a security problem

The code is under the [MIT licence](LICENSE). [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists what it uses from others.
