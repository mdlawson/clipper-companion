using Clipper.Core;
using Clipper.Formats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipperCompanion.ViewModels;

/// <summary>Opens and saves the files that hold one profile or the settings. Nothing here reaches the keyboard: what is opened still has to be saved to it.</summary>
/// <param name="firmwareVersion">Of the keyboard or backup on show, or null when it isn't known. Corsair's files need it.</param>
public sealed partial class FilesViewModel(ProfileViewModel viewer, SettingsViewModel settings, ResultMessage result, Func<string?> firmwareVersion) : ObservableObject
{
    /// <summary>Why a file couldn't be opened or saved, or an empty text.</summary>
    [ObservableProperty]
    public partial string Error { get; internal set; } = "";

    [RelayCommand]
    private void CloseError() => Error = "";

    /// <summary>Whether a profile file says more than the settings. False for one that can't be read: opening it says why.</summary>
    public static async Task<bool> IsSuggestionAsync(string path)
    {
        try
        {
            return ProfileDocument.Parse(await Task.Run(() => File.ReadAllText(path))).IsSuggestion;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Puts the settings in a profile file into the selected profile. They still have to be saved.</summary>
    public async Task OpenProfileAsync(string path)
    {
        try
        {
            string text = await Task.Run(() => File.ReadAllText(path));
            ProfileDocument? document = CorsairProfile.IsCorsairFile(text) ? null : ProfileDocument.Parse(text);
            viewer.Change(edits => edits.Open(document ?? CorsairProfile.Read(text, edits.Original)));
            Error = "";
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }

    public async Task SaveProfileAsync(string path)
    {
        if (viewer.Edits is not { } edits)
        {
            return;
        }

        try
        {
            bool isCorsair = Path.GetExtension(path).Equals(".cprofile", StringComparison.OrdinalIgnoreCase);
            string json = !isCorsair ? edits.ToFile()
                : firmwareVersion() is { } firmware ? edits.ToCorsairFile(firmware)
                : throw new InvalidDataException("A Corsair profile file needs the keyboard's firmware version, and that is not known.");
            await Task.Run(() => File.WriteAllText(path, json));
            edits.MarkSavedToFile();
            Error = "";
            result.Say(isCorsair ? "Corsair profile file saved" : "Profile file saved", SaveMessages.Shorten(path), BackupOutcome.Saved);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }

    /// <summary>Takes settings from a settings file, a Game Mode file or a backup. They still have to be saved.</summary>
    public async Task OpenSettingsAsync(string path)
    {
        try
        {
            string text = await Task.Run(() => File.ReadAllText(path));
            if (SettingsEdits.FormatOf(text) == Backup.FileFormat)
            {
                Backup backup = Backup.Parse(text);
                StoredSettings stored = StoredSettings.Read(backup.Properties, backup.Files, backup.Model);
                BoardSettings? board = stored.Board is { } read ? read with { Brightness = (int)Math.Round(read.Brightness!.Value / 10.0, MidpointRounding.AwayFromZero) * 10 } : null;
                settings.Apply(edits => edits.Take(board, stored.Game));
            }
            else
            {
                settings.Apply(edits => edits.Open(text));
            }

            Error = "";
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }

    public async Task SaveSettingsAsync(string path, bool isGameMode)
    {
        if (settings.Edits is not { } edits || (isGameMode ? edits.Game?.ToJson() : edits.Board?.ToJson()) is not { } json)
        {
            return;
        }

        try
        {
            await Task.Run(() => File.WriteAllText(path, json));
            if (isGameMode)
            {
                edits.MarkGameSavedToFile();
            }
            else
            {
                edits.MarkBoardSavedToFile();
            }

            Error = "";
            result.Say(isGameMode ? "Game Mode file saved" : "Settings file saved", SaveMessages.Shorten(path), BackupOutcome.Saved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }
}
