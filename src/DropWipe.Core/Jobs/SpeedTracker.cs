namespace DropWipe.Core.Jobs;

/// <summary>
/// Computes a 3-second sliding window throughput average and ETA (spec section 8.5).
/// </summary>
public sealed class SpeedTracker
{
    private readonly Queue<(long TimestampMs, long TotalBytes)> _samples = new();
    private readonly long _windowMs;

    public SpeedTracker(long windowMs = 3000)
    {
        _windowMs = windowMs;
    }

    public (double BytesPerSecond, TimeSpan? EstimatedRemaining) Update(long nowMs, long bytesProcessed, long totalBytes)
    {
        _samples.Enqueue((nowMs, bytesProcessed));
        while (_samples.Count > 1 && nowMs - _samples.Peek().TimestampMs > _windowMs)
        {
            _samples.Dequeue();
        }

        if (_samples.Count < 2)
            return (0, null);

        var oldest = _samples.Peek();
        long dtMs = nowMs - oldest.TimestampMs;
        if (dtMs <= 0)
            return (0, null);

        long dBytes = bytesProcessed - oldest.TotalBytes;
        if (dBytes < 0) dBytes = 0;

        double bps = dBytes * 1000.0 / dtMs;
        TimeSpan? eta = null;
        if (bps > 1.0 && totalBytes > bytesProcessed)
        {
            double secs = (totalBytes - bytesProcessed) / bps;
            if (secs < TimeSpan.MaxValue.TotalSeconds - 1)
                eta = TimeSpan.FromSeconds(secs);
        }

        return (bps, eta);
    }
}

