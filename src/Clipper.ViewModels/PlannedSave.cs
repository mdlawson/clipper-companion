using Clipper.Core;
using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>A save that the person hasn't agreed to yet. See <see cref="SaveApproval"/> for the parts.</summary>
public sealed record PlannedSave(ushort ProfileId, byte[] Stored, StoredProfile? Before, StoredProfile Wanted);
