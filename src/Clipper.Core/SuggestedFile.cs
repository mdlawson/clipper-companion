using System.Text.RegularExpressions;

namespace Clipper.Core;

/// <summary>How the command line tool tells the app which file to show. The app only shows it: whether anything is done with it is up to the person.</summary>
public static partial class SuggestedFile
{
    /// <param name="path">A full path. Windows allows no quotes in one.</param>
    public static string ToArgument(string path) => $"--suggest=\"{path}\"";

    /// <summary>The file in a command line of the app, or null.</summary>
    public static string? Of(string? commandLine) =>
        Pattern.Match(commandLine ?? "") is { Success: true } found && Path.IsPathFullyQualified(found.Groups[1].Value) ? found.Groups[1].Value : null;

    [GeneratedRegex("(?:^|\\s)\"?--suggest=\"?([^\"]+)\"")]
    private static partial Regex Pattern { get; }
}
