using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipperCompanion.ViewModels;

/// <summary>One colour that can be chosen.</summary>
/// <param name="Id">Tells the colours of one list apart.</param>
public sealed partial class ColourSlot(string id, string label) : ObservableObject
{
    public string Id => id;

    public string Label => label;

    /// <summary>Like "#ff8000".</summary>
    [ObservableProperty]
    public partial string Colour { get; set; } = "#000000";

    /// <summary>Keeps the slots, and with them the keyboard focus, when only colours changed.</summary>
    internal static IReadOnlyList<ColourSlot> Update(IReadOnlyList<ColourSlot> old, IReadOnlyList<(string Id, string Label, string Colour)> wanted)
    {
        IReadOnlyList<ColourSlot> slots = old.Select(slot => (slot.Id, slot.Label)).SequenceEqual(wanted.Select(w => (w.Id, w.Label)))
            ? old : [.. wanted.Select(w => new ColourSlot(w.Id, w.Label))];
        for (int i = 0; i < slots.Count; i++)
        {
            slots[i].Colour = wanted[i].Colour[..7];
        }

        return slots;
    }
}
