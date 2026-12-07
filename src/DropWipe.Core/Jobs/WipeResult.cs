namespace DropWipe.Core.Jobs;

public sealed record WipeItemIssue(
    string TargetPath,
    string DisplayName,
    FailureReason Reason,
    string Message,
    bool IsHardFailure);

public sealed record WipeResult(
    int SucceededCount,
    int FailedCount,
    int NoticeCount,
    long TotalBytesProcessed,
    TimeSpan Elapsed,
    bool WasCancelled,
    IReadOnlyList<WipeItemIssue> Issues)
{
    public bool HasIssues => Issues.Count > 0;
}

