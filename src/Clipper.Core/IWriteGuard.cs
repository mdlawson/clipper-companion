namespace Clipper.Core;

/// <summary>Decides which writes one save may send, checked on the finished request just before it leaves.</summary>
internal interface IWriteGuard
{
    /// <summary>Follows the requests that pass anyway.</summary>
    void Observe(ReadOnlySpan<byte> request);

    bool Allows(ReadOnlySpan<byte> request);
}
