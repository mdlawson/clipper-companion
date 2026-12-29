using Clipper.Formats;

namespace Clipper.Core.Tests;

internal static class SaveTestExtensions
{
    /// <summary>Approves and saves in one go. In the app a person approves each save.</summary>
    public static SaveResult Save(this ProfileSaver saver, ushort id, StoredProfile before, StoredProfile wanted, bool isFreezeAccepted = false) =>
        saver.Save(new SaveApproval(id, before.Raw, before, wanted, isFreezeAccepted));
}
