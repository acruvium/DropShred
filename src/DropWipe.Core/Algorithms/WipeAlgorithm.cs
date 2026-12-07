using DropWipe.Core.Localization;

namespace DropWipe.Core.Algorithms;

public sealed record WipeAlgorithm(
    string Id,
    string DisplayName,
    string ShortName,
    string SpeedNote,
    bool IsRecommended,
    bool IsLegacy,
    IReadOnlyList<PassSpec> Passes)
{
    public int PassCount => Passes.Count;
    public bool HasVerification => Passes.Any(p => p.Verify);

    public string LocalizedDisplayName => AppLocalizer.GetAlgorithmDisplayName(Id);
    public string LocalizedShortName => AppLocalizer.GetAlgorithmShortName(Id);
    public string LocalizedSummaryLine => AppLocalizer.GetAlgorithmSummary(Id, PassCount);
    public string SummaryLine => $"{PassCount}회 · {SpeedNote}";
}

