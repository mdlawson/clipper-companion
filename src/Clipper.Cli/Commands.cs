using Clipper.Core;
using Clipper.Formats;

namespace Clipper.Cli;

/// <summary>What the command line can do. It reads files and prints, and can ask the app to show one. Nothing here can reach a keyboard.</summary>
/// <param name="openApp">Gives the app a command line. Returns why that failed, or null.</param>
internal sealed class Commands(TextWriter output, TextWriter errors, Func<string, string?> openApp)
{
    public const int Fine = 0, HasProblems = 1, WrongUse = 2;

    public int Run(string[] arguments)
    {
        try
        {
            string[] words = [.. arguments.Where(word => !word.StartsWith("--", StringComparison.Ordinal) && word != "-h")];
            HashSet<string> options = [.. arguments.Except(words)];
            if (words.Length == 0 || words[0] == "help" || options.Overlaps(["--help", "-h"]))
            {
                output.Write(words.Contains("format") ? HelpTexts.Format() : HelpTexts.Overview);
                return Fine;
            }

            return words switch
            {
                ["show", var file] => Show(file, Only(options, "--json", "--macros", "--profile")),
                ["check", var file] when Only(options).Count == 0 => Check(file),
                ["open", var file] => Open(file, Only(options, "--simulate")),
                ["show" or "check" or "open", ..] => throw new ArgumentException($"{words[0]} needs one file. Put quotes around a path with spaces."),
                _ => throw new ArgumentException($"There is no command \"{words[0]}\"."),
            };
        }
        catch (ArgumentException e)
        {
            errors.WriteLine($"{e.Message} Run \"clipper-profile --help\".");
            return WrongUse;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(e.Message);
            return HasProblems;
        }
    }

    private static HashSet<string> Only(HashSet<string> options, params string[] known) =>
        options.FirstOrDefault(option => !known.Contains(option.Split('=')[0])) is { } other ? throw new ArgumentException($"{other} is not an option of this command.") : options;

    private int Check(string file)
    {
        string text = File.ReadAllText(file);
        if (!Passes(text, out bool isIso, out bool isAnsi))
        {
            return HasProblems;
        }

        output.WriteLine(isIso && isAnsi ? "OK. The app can open this file." : $"OK for keyboards with the {(isIso ? "ISO" : "ANSI")} layout only. The problems above are about the other one.");
        ProfileDocument document = ProfileDocument.Parse(text);
        foreach (string program in (document.Programs ?? []).Where(program => !File.Exists(program)))
        {
            output.WriteLine($"Note: there is no program {program} on this PC. Switching only works with the right path.");
        }

        if (document.Macros?.Count > 0)
        {
            output.WriteLine("Note: this profile has macros or typed text. Tell the person what they do, and check that the game allows them.");
        }

        return Fine;
    }

    /// <summary>Prints what is wrong. True when the file is good for at least one layout.</summary>
    private bool Passes(string text, out bool isIso, out bool isAnsi)
    {
        IReadOnlyList<string> iso = ProfileChecker.Problems(text, PlainProfile.For(KeyboardModel.Clipper.Iso)), ansi = ProfileChecker.Problems(text, PlainProfile.For(KeyboardModel.Clipper.Ansi));
        (isIso, isAnsi) = (iso.Count == 0, ansi.Count == 0);
        foreach (string problem in iso.Union(ansi))
        {
            string where = !ansi.Contains(problem) ? "Only on an ISO keyboard: " : !iso.Contains(problem) ? "Only on an ANSI keyboard: " : "";
            errors.WriteLine($"{where}{problem}");
        }

        if (!isIso && !isAnsi)
        {
            errors.WriteLine("\"clipper-profile help format\" has every name and limit.");
        }

        return isIso || isAnsi;
    }

    private int Open(string file, HashSet<string> options)
    {
        string path = Path.GetFullPath(file);
        if (!Passes(File.ReadAllText(path), out _, out _))
        {
            errors.WriteLine("Nothing was opened.");
            return HasProblems;
        }

        if (openApp($"{(options.Contains("--simulate") ? "--simulate " : "")}{SuggestedFile.ToArgument(path)}") is { } problem)
        {
            errors.WriteLine(problem);
            return HasProblems;
        }

        output.WriteLine("The app was asked to show this suggestion. Nothing is saved yet: the person looks at it there and decides. Don't press anything in the app for them.");
        return Fine;
    }

    private int Show(string file, HashSet<string> options)
    {
        bool isJson = options.Contains("--json"), hasMacros = options.Contains("--macros");
        int? only = options.FirstOrDefault(option => option.StartsWith("--profile", StringComparison.Ordinal)) is not { } chosen ? null
            : int.TryParse(chosen.Split('=').Last(), out int number) ? number : throw new ArgumentException("Choose a profile like --profile=2.");
        ShownProfile[] profiles = Read(file);
        if (only is { } n && (n < 1 || n > profiles.Length))
        {
            throw new ArgumentException($"This file has {profiles.Length} profile{(profiles.Length == 1 ? "" : "s")}.");
        }

        if (isJson)
        {
            if (profiles.Length != 1 && only is null)
            {
                throw new ArgumentException($"This file has {profiles.Length} profiles. Choose one with --profile=1 to {profiles.Length}.");
            }

            ShownProfile chosenOne = profiles[(only ?? 1) - 1];
            ProfileDocument copy = (chosenOne.Document ?? throw new InvalidDataException(chosenOne.Problem)).Copy();
            if (!hasMacros && copy.Macros?.Count > 0)
            {
                copy.Macros = null;
                errors.WriteLine("Macros and typed text were left out, because they can be private. Without the section \"macros\", they stay as they are on the keyboard. --macros includes them.");
            }

            output.WriteLine(copy.ToJson());
            return Fine;
        }

        for (int i = 0; i < profiles.Length; i++)
        {
            if (only is null || only == i + 1)
            {
                Describe(profiles.Length == 1 ? "" : $"Profile {i + 1}: ", profiles[i], hasMacros);
            }
        }

        return Fine;
    }

    private void Describe(string number, ShownProfile profile, bool hasMacros)
    {
        output.WriteLine($"{number}{profile.Name}");
        if (profile.Document is not { } document)
        {
            output.WriteLine($"  Can't be read: {profile.Problem}");
            return;
        }

        StoredProfile plain = PlainProfile.For(profile.Layout);
        ProfileDocument whole = profile.IsPartial ? ProfileEditor.Apply(plain, document).Document : document;
        IReadOnlyList<Detail> changes = ProfileChanges.Describe(plain.Document, whole, profile.Layout);
        output.WriteLine("  Compared with a plain profile (standard keys, 2.0 mm, a moving rainbow):");
        foreach (Detail change in changes.Where(change => change.Name != "Name").DefaultIfEmpty(new Detail("No difference", "")))
        {
            output.WriteLine($"  - {change.Name}{(change.Value.Length == 0 ? "" : $": {change.Value}")}");
        }

        if (hasMacros)
        {
            foreach (Detail macro in ProfileDescriptions.Macros(document))
            {
                output.WriteLine($"  - {macro.Name}: {macro.Value}");
            }
        }
        else if (document.Macros?.Count > 0)
        {
            output.WriteLine("  What the macros and typed text say is hidden, because it can be private. --macros shows it.");
        }

        if (document.Note is { } note)
        {
            output.WriteLine($"  Note: {note}");
        }

        foreach (string source in document.Sources ?? [])
        {
            output.WriteLine($"  Source: {source}");
        }

        foreach (string program in document.Programs ?? [])
        {
            output.WriteLine($"  For the program: {program}");
        }
    }

    /// <summary>The profiles in a profile file of either kind, or in a backup.</summary>
    private static ShownProfile[] Read(string file)
    {
        string text = File.ReadAllText(file);
        if (CorsairProfile.IsCorsairFile(text))
        {
            StoredProfile plain = PlainProfile.For(KeyboardModel.Clipper.Iso);
            ProfileDocument document = CorsairProfile.Read(text, plain);
            return [new(document.Name ?? "Profile without a name", document, null, plain.Layout, IsPartial: true)];
        }

        if (text.Contains($"\"{Backup.FileFormat}\"", StringComparison.Ordinal))
        {
            Backup backup = Backup.Parse(text);
            KeyLayout layout = KeyboardSettings.Read(backup.Properties).LayoutOf(backup.Model);
            return [.. StoredProfile.ReadAll(backup.Files, layout).Select(entry => new ShownProfile(entry.Profile?.Name ?? "Unknown name", entry.Profile?.Document, entry.Problem, layout, IsPartial: false))];
        }

        ProfileDocument own = ProfileDocument.Parse(text);
        bool fitsIso = ProfileChecker.Problems(text, PlainProfile.For(KeyboardModel.Clipper.Iso)).Count == 0;
        return fitsIso || ProfileChecker.Problems(text, PlainProfile.For(KeyboardModel.Clipper.Ansi)).Count == 0
            ? [new(own.Name ?? "Profile without a name", own, null, fitsIso ? KeyboardModel.Clipper.Iso : KeyboardModel.Clipper.Ansi, IsPartial: true)]
            : throw new InvalidDataException("This file has mistakes. \"clipper-profile check\" lists them.");
    }

    /// <param name="Document">Null when it can't be read.</param>
    /// <param name="IsPartial">Whether sections can be missing.</param>
    private sealed record ShownProfile(string Name, ProfileDocument? Document, string? Problem, KeyLayout Layout, bool IsPartial);
}
