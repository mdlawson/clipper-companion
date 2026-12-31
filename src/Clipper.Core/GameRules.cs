using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clipper.Core;

/// <summary>A program on the person's list, and the profile that the keyboard should use while it is in front.</summary>
/// <param name="Program">The full path of its file. The name alone would mix up two games that share one.</param>
/// <param name="ProfileId">The number of the profile's file, which stays the same when the profile is moved or renamed.</param>
public sealed record GameRule(string Program, ushort ProfileId)
{
    public string Name => Path.GetFileNameWithoutExtension(Program);
}

/// <summary>
/// The person's list of programs. Each line is their standing yes to switching to that profile, and back, without asking again. Only which profile is
/// in use may change that way. docs/formats.md has the file.
/// </summary>
public sealed partial class GameRules
{
    public const string FileFormat = "clipper-game-rules";
    private const int Version = 1;

    private static readonly JsonSerializerOptions Layout = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private GameRules(bool isOn, IReadOnlyList<GameRule> rules) => (IsOn, Rules) = (isOn, rules);

    /// <summary>An empty list does nothing, so it can be on.</summary>
    public static GameRules None { get; } = new(true, []);

    public bool IsOn { get; }

    public IReadOnlyList<GameRule> Rules { get; }

    /// <summary>
    /// The line for a program. Some games are in a folder with a version number, which changes with each update. So without a line for exactly this path, one counts
    /// whose path differs only in the numbers of its folders.
    /// </summary>
    public GameRule? Find(string? program) => FindExactly(program)
        ?? (program is null ? null : Rules.FirstOrDefault(rule => WithoutNumbers(rule.Program).Equals(WithoutNumbers(program), StringComparison.OrdinalIgnoreCase)));

    public GameRules Turn(bool isOn) => new(isOn, Rules);

    /// <summary>A program has one profile, so an earlier line for it is replaced.</summary>
    /// <exception cref="InvalidDataException">It isn't the full path of a program.</exception>
    public GameRules With(GameRule rule) => new(IsOn, [.. Without(rule.Program).Rules, Checked(rule)]);

    public GameRules Without(string program) => new(IsOn, [.. Rules.Where(rule => rule != FindExactly(program))]);

    /// <summary>For a profile that was deleted. Its number can be given to a new one later.</summary>
    public GameRules WithoutProfile(ushort id) => new(IsOn, [.. Rules.Where(rule => rule.ProfileId != id)]);

    public string ToJson() => JsonSerializer.Serialize(new Stored(FileFormat, Version, IsOn, [.. Rules.Select(rule => new StoredRule(rule.Program, rule.ProfileId))]), Layout);

    /// <exception cref="InvalidDataException">It isn't such a file, or a newer one.</exception>
    public static GameRules Parse(string json)
    {
        try
        {
            Stored? stored = JsonSerializer.Deserialize<Stored>(json, Layout);
            if (stored is not { Format: FileFormat, Games: { } games })
            {
                throw new InvalidDataException("The list of games can't be read.");
            }

            if (stored.Version != Version)
            {
                throw new InvalidDataException("The list of games is from a newer version of this app.");
            }

            return games.Aggregate(new GameRules(stored.IsOn, []), (rules, game) => rules.With(new GameRule(game?.Program ?? "", game?.Profile ?? 0)));
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The list of games can't be read.");
        }
    }

    private GameRule? FindExactly(string? program) => Rules.FirstOrDefault(rule => rule.Program.Equals(program, StringComparison.OrdinalIgnoreCase));

    private static string WithoutNumbers(string program) => Path.Combine(Numbers.Replace(Path.GetDirectoryName(program) ?? "", "#"), Path.GetFileName(program));

    [GeneratedRegex(@"[0-9]+(\.[0-9]+)*")]
    private static partial Regex Numbers { get; }

    private static GameRule Checked(GameRule rule) =>
        Path.IsPathFullyQualified(rule.Program) && Path.GetExtension(rule.Program).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            ? rule : throw new InvalidDataException("Choose a program, a file that ends in .exe.");

    private sealed record Stored(string? Format, int Version, bool IsOn, StoredRule?[]? Games);

    private sealed record StoredRule(string? Program, ushort Profile);
}

/// <summary>Keeps the list in one file.</summary>
public sealed class GameRulesStore(string path)
{
    /// <summary>The list, and why it couldn't be read or null. Then nothing is switched.</summary>
    public (GameRules Rules, string? Problem) Load()
    {
        try
        {
            return File.Exists(path) ? (GameRules.Parse(File.ReadAllText(path)), null) : (GameRules.None, null);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return (GameRules.None, e.Message);
        }
    }

    /// <summary>The old list stays complete when this is cut off.</summary>
    public void Save(GameRules rules)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", rules.ToJson());
        File.Move(path + ".new", path, overwrite: true);
    }
}
