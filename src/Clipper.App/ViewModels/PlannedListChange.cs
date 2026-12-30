using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

public enum ListChangeKind
{
    New,
    Copy,
    Delete,
    Use,
    MoveUp,
    MoveDown,
}

/// <summary>What creating, deleting, moving or choosing a profile would do, for the person to agree to.</summary>
/// <param name="Problem">Why it isn't possible now, or null.</param>
/// <param name="Change">Null when it isn't possible.</param>
/// <param name="Name">The profile that it is about.</param>
public sealed record PlannedListChange(string Title, string? Problem, ProfileListChange? Change, string Name, IReadOnlyList<Detail> Details);
