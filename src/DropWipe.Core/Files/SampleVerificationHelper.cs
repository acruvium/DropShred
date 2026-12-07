using System.Security.Cryptography;

namespace DropWipe.Core.Files;

/// <summary>
/// Selects representative byte ranges for fast sample verification (~5-10% of file length).
/// </summary>
public static class SampleVerificationHelper
{
    public const int SampleWindowSize = 64 * 1024; // 64 KB
    public const int FullVerifyThreshold = 256 * 1024; // <= 256 KB verified in full

    public static IReadOnlyList<(long Offset, int Length)> GetSampleRanges(long totalLength)
    {
        if (totalLength <= 0)
            return [];

        if (totalLength <= FullVerifyThreshold)
            return [(0, (int)totalLength)];

        var offsets = new SortedSet<long>();
        long maxStart = totalLength - SampleWindowSize;

        // Always verify head, middle, and tail
        offsets.Add(0);
        long mid = Align16((totalLength / 2) - (SampleWindowSize / 2));
        offsets.Add(Math.Clamp(mid, 0, maxStart));
        offsets.Add(Align16(maxStart));

        // Add random intermediate windows targeting ~5% coverage (between 5 and 32 windows total)
        int targetWindows = (int)Math.Clamp(Math.Ceiling(totalLength * 0.05 / SampleWindowSize), 5, 32);
        long slotCount = Math.Max(1, maxStart / SampleWindowSize);

        for (int attempt = 0; attempt < targetWindows * 3 && offsets.Count < targetWindows; attempt++)
        {
            long randomSlot = NextInt64(slotCount + 1);
            long candidate = Align16(Math.Min(maxStart, randomSlot * SampleWindowSize));
            offsets.Add(candidate);
        }

        var ranges = new List<(long Offset, int Length)>(offsets.Count);
        foreach (long off in offsets)
        {
            int len = (int)Math.Min(SampleWindowSize, totalLength - off);
            if (len > 0)
                ranges.Add((off, len));
        }

        return ranges;
    }

    private static long Align16(long value) => (value / 16) * 16;

    private static long NextInt64(long maxExclusive)
    {
        if (maxExclusive <= 1) return 0;
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        ulong val = BitConverter.ToUInt64(bytes);
        return (long)(val % (ulong)maxExclusive);
    }
}

