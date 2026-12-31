using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>A line in the list of profiles.</summary>
public sealed partial class ProfileItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string Name { get; set; } = "";

    /// <summary>"Active", "Edited", or that the profile can't be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string Note { get; set; } = "";

    public string SpokenName => Note.Length == 0 ? Name : $"{Name}, {Note}";

    /// <summary>Screen readers use this for the list item.</summary>
    public override string ToString() => SpokenName;
}
