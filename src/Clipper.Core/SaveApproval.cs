using Clipper.Formats;

namespace Clipper.Core;

/// <summary>
/// A person's yes to one save, of exactly this content. Nothing can be written to any keyboard without one, and it works once. Only make
/// one when the person has just seen what will change and pressed the button to save it.
/// </summary>
/// <param name="stored">The profile file on the keyboard. Nothing is written if it is another one by now.</param>
/// <param name="before">The profile as it was read, or null when it can't be read and is replaced as a whole.</param>
/// <param name="isFreezeAccepted">Needed when a stored profile has too many lighting layers: the person knows that the keyboard may freeze.</param>
public sealed class SaveApproval(ushort profileId, byte[] stored, StoredProfile? before, StoredProfile wanted, bool isFreezeAccepted = false)
{
    private int _uses;

    public ushort ProfileId { get; } = profileId;

    public byte[] Stored { get; } = stored;

    public StoredProfile? Before { get; } = before;

    public StoredProfile Wanted { get; } = wanted;

    public bool IsFreezeAccepted { get; } = isFreezeAccepted;

    /// <summary>Called before the keyboard is opened.</summary>
    /// <exception cref="CommandNotAllowedException">It was used before.</exception>
    internal void Use()
    {
        if (Interlocked.Increment(ref _uses) != 1)
        {
            throw new CommandNotAllowedException("This save was already done once.");
        }
    }
}
