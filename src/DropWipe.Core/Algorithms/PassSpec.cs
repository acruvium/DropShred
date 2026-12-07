using DropWipe.Core.Patterns;

namespace DropWipe.Core.Algorithms;

public enum PassKind
{
    Random,
    Constant
}

public enum VerifyMode
{
    None = 0,
    Full = 1,
    Sample = 2
}

/// <summary>
/// Describes a single overwrite pass within a <see cref="WipeAlgorithm"/>.
/// </summary>
public sealed record PassSpec(PassKind Kind, byte[]? ConstantBytes = null, VerifyMode VerifyMode = VerifyMode.None)
{
    public bool Verify => VerifyMode != VerifyMode.None;

    public static PassSpec Random(VerifyMode verify = VerifyMode.None) => new(PassKind.Random, null, verify);
    public static PassSpec Zero(VerifyMode verify = VerifyMode.None) => new(PassKind.Constant, [0x00], verify);
    public static PassSpec One(VerifyMode verify = VerifyMode.None) => new(PassKind.Constant, [0xFF], verify);
    public static PassSpec Constant(params byte[] pattern) => new(PassKind.Constant, pattern, VerifyMode.None);

    public IPatternSource CreatePatternSource() => Kind switch
    {
        PassKind.Random => new AesCtrPattern(),
        PassKind.Constant => new ConstantPattern(ConstantBytes ?? [0x00]),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };
}

