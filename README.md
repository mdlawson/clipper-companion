# Clipper Companion

An unofficial Windows app for the Corsair Clipper Pro Mini 60 keyboard (USB 1b1c:2b31). It changes the keyboard's profiles without Corsair's Web
Hub: a colour for every key, effects, key assignments, tap and hold, press distances, Rapid Trigger and FlashTap. It also makes backups.

Not affiliated with Corsair. Only firmware 2.0.70 is supported. It is early: what was never tried on a real keyboard comes with
a warning.

## What you need

- Windows 11, or Windows 10 version 1809 or later. It was built on Windows 11 x64 only.
- [.NET SDK 10](https://dotnet.microsoft.com/download), at least the version in `global.json`.
- To run the app: [WinApp CLI](https://github.com/microsoft/winappcli) 0.9 (`winget install Microsoft.WinAppCli`) and Developer Mode (Settings,
  System, Advanced). The app is registered from the build folder, so it needs no certificate.

No keyboard is needed.

## Build and test

In PowerShell, from this folder:

```powershell
dotnet build src/Clipper.App
dotnet test tests/Clipper.Formats.Tests
dotnet test tests/Clipper.Core.Tests
```

NuGet gets the packages the first time, in the versions of the `packages.lock.json` files. `dotnet test tests/Clipper.Firmware.Tests` also runs
the keyboard's own firmware in an emulator. It [downloads that from Corsair](tests/Clipper.Firmware.Tests/README.md) the first time.

## Run

With a simulated keyboard:

```powershell
winapp run src/Clipper.App --detach -- --simulate
```

`--simulate=missing`, `conflict`, `freeze` or `sixlayers` show what the app does when something is wrong, and `--theme=light` or `--theme=dark` choose
the colours. It is called "Clipper Companion (dev)" and has its own backups, so it never replaces an installed version. Without `--simulate` it reads the real keyboard. It only writes when you press a button and confirm, apart from switching profiles for the games on your own list, which is not possible on a real keyboard yet.

`tests/ui/ui-tests.ps1 -DesktopIsFree` tests the window with the simulated keyboard. It takes over the mouse and the keyboard for about five minutes.
With `-Sandbox` instead, it runs in Windows Sandbox. That has to be turned on in Windows and opened once from the Start menu, and its window must not be minimised. The script moves that window off the screen, because otherwise some tests would move your own mouse pointer. The script turns off Smart App Control inside that sandbox only, because it would block the app.

## Install or update

`powershell -ExecutionPolicy Bypass -File tools/update-app.ps1` builds the last commit and installs it as "Clipper Companion", or updates it. It asks a running
copy to quit first, which finishes a save and asks about unsaved changes. Backups stay. The app runs from `AppPackages/installed`, so keep that folder.

## Guided test on a real keyboard

`dotnet run --project tools/Clipper.GuidedTest -- --simulate` shows how it goes without a keyboard. With `--real-keyboard` it changes one profile
of your keyboard, asks you to try some keys, and puts the profile back. It asks before every save. `--session=2` (macros and settings) and `--session=3`
(creating and deleting a profile) follow the same steps.

## More

- [docs/formats.md](docs/formats.md): the files on the keyboard, and how each fact is known
- [docs/firmware.md](docs/firmware.md): limits and answers of the firmware
- [docs/fn-layer.md](docs/fn-layer.md): what keys do with Fn
- [docs/ideas.md](docs/ideas.md): notes on later features and other keyboards
- [STATUS.md](STATUS.md): what is done and what comes next
- [CLAUDE.md](CLAUDE.md): the rules for working on this, for Claude and for people. You don't need Claude for anything here.

Never commit a backup or a profile from a real keyboard: macros and typed text are private.
