using System.Collections.ObjectModel;
using Clipper.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>One line in the list of backups.</summary>
public sealed class BackupItem(StoredBackup backup)
{
    public StoredBackup Backup { get; } = backup;

    public string When { get; } = $"{backup.CreatedAt.ToLocalTime():g}";

    public string Reason { get; } = backup.Reason switch
    {
        BackupReason.BeforeSave => "Before a save",
        BackupReason.CopiedIn => "Copied in",
        _ => "Made by hand",
    };

    public string Profiles { get; } = backup.Problem is null ? string.Join(", ", backup.ProfileNames) : "Can't be read";

    public string SpokenName => $"{When}, {Reason}, {Profiles}";
}

/// <summary>The backups in the app's own folder.</summary>
/// <param name="oldFolder">Where earlier versions put backups. Only read, and only copied from when the person asks.</param>
public sealed partial class BackupsViewModel(BackupStore store, string oldFolder) : ObservableObject
{
    private IReadOnlyList<string> _outside = [];

    public ObservableCollection<BackupItem> Items { get; } = [];

    public string Explanation { get; } =
        $"The app keeps these in its own folder. It makes one of your profiles and settings before every save, and keeps the newest {BackupStore.AutomaticToKeep} of those and the oldest one. "
        + "Yours stay until you delete them. Uninstalling the app deletes them all, so save a copy of any you want to keep.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanOpen))]
    public partial BackupItem? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    public bool CanOpen => Selected is { Backup.Problem: null };

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>What went wrong, or an empty text.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>The button for backups that earlier versions left in Documents, or an empty text when there are none.</summary>
    [ObservableProperty]
    public partial string CopyInLabel { get; private set; } = "";

    public async Task LoadAsync()
    {
        string? selected = Selected?.Backup.Path;
        try
        {
            (IReadOnlyList<StoredBackup> list, _outside) = await Task.Run(() => (store.List(), store.FindOutside(oldFolder)));
            Items.Clear();
            foreach (StoredBackup backup in list)
            {
                Items.Add(new BackupItem(backup));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = e.Message;
        }

        Selected = Items.FirstOrDefault(item => item.Backup.Path == selected) ?? Items.FirstOrDefault();
        IsEmpty = Items.Count == 0;
        CopyInLabel = _outside.Count switch
        {
            0 => "",
            1 => "Copy in 1 backup from Documents",
            var count => $"Copy in {count} backups from Documents",
        };
    }

    public Task CopyInAsync() => ChangeAsync(() => store.CopyIn(_outside) is var failed and > 0
        ? $"{(failed == 1 ? "1 file is" : $"{failed} files are")} not a Clipper backup, or damaged, and left out." : "");

    public Task DeleteAsync() => Selected is not { } item ? Task.CompletedTask : ChangeAsync(() =>
    {
        store.Delete(item.Backup);
        return "";
    });

    public Task SaveCopyAsync(string path) => Selected is not { } item ? Task.CompletedTask : ChangeAsync(() =>
    {
        File.WriteAllBytes(path, File.ReadAllBytes(item.Backup.Path));
        return "";
    });

    private async Task ChangeAsync(Func<string> change)
    {
        try
        {
            Problem = await Task.Run(change);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Problem = e.Message;
        }

        await LoadAsync();
    }
}
