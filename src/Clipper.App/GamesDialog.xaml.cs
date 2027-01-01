using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace ClipperCompanion;

/// <summary>The person's list of games. Only its Add button and the programs of a suggested profile, after the person agreed, add one.</summary>
public sealed partial class GamesDialog : ContentDialog
{
    public GamesDialog(GamesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public GamesViewModel ViewModel { get; }

    public static bool HasNoText(string text) => text.Length == 0;

    private void OnStartupChecked(bool? value) => ViewModel.StartsWithWindows = value == true;

    private async void OnAdd(object sender, RoutedEventArgs e) => await ViewModel.AddGameAsync();

    private async void OnRemove(object sender, RoutedEventArgs e) => await ViewModel.RemoveAsync();

    private async void OnChooseFile(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
            FileTypeFilter = { ".exe" },
        };
        if ((await picker.PickSingleFileAsync())?.Path is { } path)
        {
            ViewModel.Choose(path);
        }
    }
}
