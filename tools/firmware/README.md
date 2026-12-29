# Tests against the keyboard's own firmware

The tests in `tests/Clipper.Core.Tests/Firmware` let the app's code read and write a keyboard that runs the real firmware 2.0.70 in an emulator.

**They don't run yet: the emulator is not part of the project.** They are written against `IFirmwareEmulator`, and `dotnet test` reports them as
skipped. Skipped means not checked, never passed. The same conversations do run against the app's simulated keyboard, with the answers that
[docs/firmware.md](../../docs/firmware.md) describes.

`get-firmware.ps1` downloads the firmware from Corsair into `tools/firmware/.cache`, which git ignores, and checks its SHA-256. If Corsair's server
refuses, it says which address to open in a browser and where to save the file.

**Never commit the firmware, parts of it, or answers recorded from it.** Write what you learn into `docs/` in your own words.
