namespace DropWipe.Core.Patterns;

/// <summary>
/// Generates deterministic or cryptographic overwrite bytes for a given file offset.
/// </summary>
public interface IPatternSource : IDisposable
{
    /// <summary>
    /// Fills <paramref name="buffer"/> with the pattern corresponding to <paramref name="offset"/>.
    /// </summary>
    void Fill(Span<byte> buffer, long offset);
}

