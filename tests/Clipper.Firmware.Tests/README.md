# Tests against the keyboard's own firmware

These run the real firmware 2.0.70 in an emulator (Unicorn, through its .NET package) on this PC. No keyboard is needed or used.

```powershell
dotnet test tests/Clipper.Firmware.Tests
```

- `FirmwareRulesTests` checks the rules in [docs/firmware.md](../../docs/firmware.md) without any of the app's code.
- `ConversationTests` checks that the app's simulated keyboard answers like the firmware, byte for byte.
- `AppOnFirmwareTests` saves with the app's own code, then looks at what the firmware does with it, also after unplugging.

The first run downloads the firmware from Corsair (90 KB) into `.cache` here, which git ignores, and checks its SHA-256. Without it, the tests are
reported as **skipped**, with the reason. On GitHub that fails the check on `main` and gives a warning in a pull request. Skipped means not checked, never passed. If Corsair refuses the download, the reason says which address
to open in a browser and where to save the file.

The emulator has no USB, key scanning, real lights or timing, and doesn't show what assigned mouse and media keys send. It starts without the settings of Game Mode, and brightness always reads as 0. So a
passing test doesn't show how a real keyboard feels, or that it accepts everything.

**Never commit the firmware, parts of it, or answers recorded from it.** Write what you learn into `docs/` in your own words.

Unicorn is under the GPL 2, and this project under the MIT licence. Only this test project uses it. Don't reference it from the app, and don't
hand out compiled copies of these tests.
