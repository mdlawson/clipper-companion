namespace Tombo.Formats;

/// <summary>The names that this app's own files start with. Until January 2027 they began with "clipper-", and such files open like the others.</summary>
public static class FileFormats
{
    public const string Profile = "tombo-profile";
    public const string Backup = "tombo-backup";
    public const string Keyboard = "tombo-keyboard";
    public const string GameMode = "tombo-game-mode";
    public const string GameRules = "tombo-game-rules";

    /// <summary>Today's name for an old one. Any other stays as it is.</summary>
    public static string? Current(string? name) => name switch
    {
        "clipper-profile" => Profile,
        OldBackup => Backup,
        "clipper-keyboard" => Keyboard,
        "clipper-game-mode" => GameMode,
        "clipper-game-rules" => GameRules,
        _ => name,
    };

    /// <summary>Whether a text looks like a backup, also when it is damaged.</summary>
    public static bool LooksLikeBackup(string text) =>
        text.Contains($"\"{Backup}\"", StringComparison.Ordinal) || text.Contains($"\"{OldBackup}\"", StringComparison.Ordinal);

    private const string OldBackup = "clipper-backup";
}
