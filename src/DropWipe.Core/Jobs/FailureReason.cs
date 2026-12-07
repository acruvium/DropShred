using DropWipe.Core.Localization;

namespace DropWipe.Core.Jobs;

public enum FailureReason
{
    None = 0,
    InUse,
    AccessDenied,
    ProtectedPath,
    HardLink,
    VerificationFailed,
    DiskError,
    NotGuaranteed,
    CloudPlaceholder,
    QuotaLimited,
    NotFound
}

public static class FailureReasonMessages
{
    public static string ToUserMessage(FailureReason reason) =>
        AppLocalizer.GetFailureMessage(reason);

    public static bool IsHardFailure(FailureReason reason) => reason is
        FailureReason.InUse or
        FailureReason.AccessDenied or
        FailureReason.ProtectedPath or
        FailureReason.VerificationFailed or
        FailureReason.DiskError or
        FailureReason.NotFound;
}

