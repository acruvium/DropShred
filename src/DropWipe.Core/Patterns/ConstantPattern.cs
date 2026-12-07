using System.Runtime.CompilerServices;

namespace DropWipe.Core.Patterns;

/// <summary>
/// Repeating fixed-byte or multi-byte (e.g., 3-byte Gutmann) overwrite pattern.
/// </summary>
public sealed class ConstantPattern : IPatternSource
{
    private readonly byte[] _pattern;
    private readonly byte[] _tile;

    public ConstantPattern(params byte[] pattern)
    {
        if (pattern is null || pattern.Length == 0)
            throw new ArgumentException("Pattern must contain at least one byte.", nameof(pattern));

        _pattern = pattern.ToArray();

        // Build a 4096-byte (or multiple of pattern.Length) tile for fast Span.CopyTo filling.
        int tileLen = _pattern.Length == 1
            ? 4096
            : ((4096 / _pattern.Length) * _pattern.Length);
        if (tileLen == 0) tileLen = _pattern.Length;

        _tile = new byte[tileLen];
        if (_pattern.Length == 1)
        {
            Array.Fill(_tile, _pattern[0]);
        }
        else
        {
            for (int i = 0; i < _tile.Length; i++)
                _tile[i] = _pattern[i % _pattern.Length];
        }
    }

    public ReadOnlySpan<byte> PatternBytes => _pattern;

    public void Fill(Span<byte> buffer, long offset)
    {
        if (buffer.IsEmpty) return;

        if (_pattern.Length == 1)
        {
            buffer.Fill(_pattern[0]);
            return;
        }

        int phase = (int)(offset % _pattern.Length);
        if (phase < 0) phase += _pattern.Length;

        int written = 0;
        if (phase != 0)
        {
            int head = Math.Min(buffer.Length, _tile.Length - phase);
            _tile.AsSpan(phase, head).CopyTo(buffer);
            written += head;
        }

        while (written < buffer.Length)
        {
            int chunk = Math.Min(buffer.Length - written, _tile.Length);
            _tile.AsSpan(0, chunk).CopyTo(buffer.Slice(written, chunk));
            written += chunk;
        }
    }

    public void Dispose()
    {
        // Nothing sensitive to clear.
    }
}

