namespace DropWipe.Core.Jobs;

public enum DriveItemRunState
{
    Pending,
    Wiping,
    Completed,
    Cancelled,
    Failed
}

public sealed record WipeProgress(
    WipeMode Mode,
    int CompletedItems,
    int TotalItems,
    long BytesProcessed,
    long TotalBytes,
    double BytesPerSecond,
    TimeSpan? EstimatedRemaining,
    string CurrentItemName,
    int CurrentPass,
    int TotalPasses,
    double? CurrentDrivePercent = null,
    string? CurrentDriveRoot = null,
    IReadOnlyDictionary<string, (DriveItemRunState State, double Percent, TimeSpan? Elapsed)>? DriveStates = null)
{
    public int PercentComplete
    {
        get
        {
            if (TotalBytes > 0)
            {
                int pct = (int)Math.Clamp(Math.Round(BytesProcessed * 100.0 / TotalBytes), 0, 100);
                return pct;
            }
            if (TotalItems > 0)
            {
                return (int)Math.Clamp(Math.Round(CompletedItems * 100.0 / TotalItems), 0, 100);
            }
            return 0;
        }
    }
}

