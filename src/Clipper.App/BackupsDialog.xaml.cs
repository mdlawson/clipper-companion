using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.Storage;
using Windows.System;

namespace ClipperCompanion;

/// <summary>Lists the app's backups. Opening one closes the dialog and leaves the rest to the page.</summary>
public sealed partial class BackupsDialog : ContentDialog
{
    public BackupsDialog(BackupsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public BackupsViewModel ViewModel { get; }

    /// <summary>The backup to open, or null.</summary>
    public string? PathToOpen { get; private set; }

    /// <summary>True when the person wants to pick a file themselves.</summary>
    public bool WantsFile { get; private set; }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        PathToOpen = ViewModel.Selected?.Backup.Path;
        Hide();
    }

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        WantsFile = true;
        Hide();
    }

    private async void OnSaveCopy(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is not { } item)
        {
            return;
        }

        var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileName(item.Backup.Path),
            DefaultFileExtension = ".json",
        };
        picker.FileTypeChoices.Add("Clipper backup", [".json"]);
        if ((await picker.PickSaveFileAsync())?.Path is { } path)
        {
            ViewModel.Selected = item;
            await ViewModel.SaveCopyAsync(path);
        }
    }

    private async void OnShowInFolder(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is not { } item)
        {
            return;
        }

        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(item.Backup.Path);
            await Launcher.LaunchFolderAsync(await file.GetParentAsync(), new FolderLauncherOptions { ItemsToSelect = { file } });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await ViewModel.LoadAsync(); // it is gone
        }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        DeleteFlyout.Hide();
        await ViewModel.DeleteAsync();
    }

    private async void OnCopyIn(object sender, RoutedEventArgs e) => await ViewModel.CopyInAsync();
}
