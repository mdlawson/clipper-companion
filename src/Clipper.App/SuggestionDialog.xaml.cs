using ClipperCompanion.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace ClipperCompanion;

/// <summary>Shows a suggested profile, and asks where it should go. It saves nothing itself.</summary>
public sealed partial class SuggestionDialog : ContentDialog
{
    public SuggestionDialog(SuggestionViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SuggestionViewModel ViewModel { get; }
}
