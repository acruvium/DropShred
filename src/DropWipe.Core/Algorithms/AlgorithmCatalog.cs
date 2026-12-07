namespace DropWipe.Core.Algorithms;

/// <summary>
/// Built-in wipe algorithms specified in section 4.3 of the DropWipe specification.
/// </summary>
public static class AlgorithmCatalog
{
    public const string DefaultAlgorithmId = "rand1";

    public static WipeAlgorithm Zero1 { get; } = new(
        Id: "zero1",
        DisplayName: "빠른 삭제 (0 채우기)",
        ShortName: "0 채우기 1회",
        SpeedNote: "1배",
        IsRecommended: false,
        IsLegacy: false,
        Passes: [PassSpec.Zero()]);

    public static WipeAlgorithm Random1 { get; } = new(
        Id: "rand1",
        DisplayName: "난수 1회",
        ShortName: "난수 1회",
        SpeedNote: "1배",
        IsRecommended: true,
        IsLegacy: false,
        Passes: [PassSpec.Random()]);

    public static WipeAlgorithm Random1Verify { get; } = new(
        Id: "rand1v",
        DisplayName: "난수 1회 + 빠른 샘플 검증",
        ShortName: "난수 1회 + 샘플 검증",
        SpeedNote: "약 1.1배",
        IsRecommended: false,
        IsLegacy: false,
        Passes: [PassSpec.Random(VerifyMode.Sample)]);

    public static WipeAlgorithm Dod3 { get; } = new(
        Id: "dod3",
        DisplayName: "DoD 5220.22-M",
        ShortName: "DoD 3회",
        SpeedNote: "약 4배",
        IsRecommended: false,
        IsLegacy: false,
        Passes:
        [
            PassSpec.Zero(),
            PassSpec.One(),
            PassSpec.Random(VerifyMode.Full)
        ]);

    public static WipeAlgorithm Schneier7 { get; } = new(
        Id: "sch7",
        DisplayName: "7회 (Schneier)",
        ShortName: "Schneier 7회",
        SpeedNote: "7배",
        IsRecommended: false,
        IsLegacy: true,
        Passes:
        [
            PassSpec.One(),
            PassSpec.Zero(),
            PassSpec.Random(),
            PassSpec.Random(),
            PassSpec.Random(),
            PassSpec.Random(),
            PassSpec.Random()
        ]);

    public static WipeAlgorithm Gutmann35 { get; } = new(
        Id: "gut35",
        DisplayName: "Gutmann 35회",
        ShortName: "Gutmann 35회",
        SpeedNote: "35배",
        IsRecommended: false,
        IsLegacy: true,
        Passes: BuildGutmannPasses());

    public static IReadOnlyList<WipeAlgorithm> All { get; } =
    [
        Zero1,
        Random1,
        Random1Verify,
        Dod3,
        Schneier7,
        Gutmann35
    ];

    public static IReadOnlyList<WipeAlgorithm> GetVisible(bool includeLegacy) =>
        includeLegacy ? All : All.Where(a => !a.IsLegacy).ToList();

    public static WipeAlgorithm GetById(string? id) =>
        All.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Random1;

    private static IReadOnlyList<PassSpec> BuildGutmannPasses()
    {
        var passes = new List<PassSpec>(35);
        for (int i = 0; i < 4; i++) passes.Add(PassSpec.Random());

        // 27 fixed patterns from Peter Gutmann (1996) passes 5..31
        passes.Add(PassSpec.Constant(0x55));
        passes.Add(PassSpec.Constant(0xAA));
        passes.Add(PassSpec.Constant(0x92, 0x49, 0x24));
        passes.Add(PassSpec.Constant(0x49, 0x24, 0x92));
        passes.Add(PassSpec.Constant(0x24, 0x92, 0x49));
        passes.Add(PassSpec.Constant(0x00));
        passes.Add(PassSpec.Constant(0x11));
        passes.Add(PassSpec.Constant(0x22));
        passes.Add(PassSpec.Constant(0x33));
        passes.Add(PassSpec.Constant(0x44));
        passes.Add(PassSpec.Constant(0x55));
        passes.Add(PassSpec.Constant(0x66));
        passes.Add(PassSpec.Constant(0x77));
        passes.Add(PassSpec.Constant(0x88));
        passes.Add(PassSpec.Constant(0x99));
        passes.Add(PassSpec.Constant(0xAA));
        passes.Add(PassSpec.Constant(0xBB));
        passes.Add(PassSpec.Constant(0xCC));
        passes.Add(PassSpec.Constant(0xDD));
        passes.Add(PassSpec.Constant(0xEE));
        passes.Add(PassSpec.Constant(0xFF));
        passes.Add(PassSpec.Constant(0x92, 0x49, 0x24));
        passes.Add(PassSpec.Constant(0x49, 0x24, 0x92));
        passes.Add(PassSpec.Constant(0x24, 0x92, 0x49));
        passes.Add(PassSpec.Constant(0x6D, 0xB6, 0xDB));
        passes.Add(PassSpec.Constant(0xB6, 0xDB, 0x6D));
        passes.Add(PassSpec.Constant(0xDB, 0x6D, 0xB6));

        for (int i = 0; i < 4; i++) passes.Add(PassSpec.Random());
        return passes;
    }
}

