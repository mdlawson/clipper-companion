# Contributing

Problems, ideas and changes are welcome. `README.md` says how to build, test and run the app. You don't need the keyboard: a simulated one is built in.

## Reporting a problem

Say which version of Windows and which firmware you have, what you did, and what happened instead of what you expected.

**Don't attach a backup, a profile or a log without looking at it.** Macros and typed text are in backups and profiles in plain form.

## Changing something

1. Read the rules in [CLAUDE.md](CLAUDE.md). They hold for people, too. The most important ones protect keyboards: nothing is written without a person's yes, and
   new kinds of commands need the maintainer's agreement first. Open an issue before you start on one of those.
2. Keep the change small, and add a test for it.
3. Run these. GitHub runs them as well:

   ```powershell
   dotnet test tests/Clipper.Formats.Tests
   dotnet test tests/Clipper.Core.Tests
   dotnet test tests/Clipper.ViewModels.Tests
   dotnet build src/Clipper.App
   ```

4. If you change how the app talks to the keyboard, also run `dotnet test tests/Clipper.Firmware.Tests`. It downloads the keyboard's firmware from Corsair.
   GitHub runs it too, but in a pull request it only warns when Corsair refuses the download. Skipped means not checked. If you change the window, also run the [UI tests](README.md#run). GitHub runs those only after a change is on `main`.
5. Say in the pull request what you checked and what you didn't. If you tried it on a real keyboard, say exactly what.

Never commit Corsair's firmware or parts of it, or anything read from a real keyboard.

## Other keyboards

The app opens the Clipper Pro Mini 60 (USB 1b1c:2b31) and the Vanguard Pro 96 (1b1c:2b0e). Nobody has tried it on a real Vanguard yet. If you have one and accept the
risk, say what worked and what didn't, without attaching a backup. Another model first needs the checks in [CLAUDE.md](CLAUDE.md). [docs/ideas.md](docs/ideas.md) has what is known.
