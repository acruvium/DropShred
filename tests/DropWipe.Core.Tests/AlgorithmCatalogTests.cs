using DropWipe.Core.Algorithms;
using DropWipe.Core.Patterns;
using Xunit;

namespace DropWipe.Core.Tests;

public class AlgorithmCatalogTests
{
    [Fact]
    public void Catalog_ContainsExpectedAlgorithmsAndLegacyFiltering()
    {
        Assert.Equal("rand1", AlgorithmCatalog.DefaultAlgorithmId);
        Assert.Equal(6, AlgorithmCatalog.All.Count);

        var defaultVisible = AlgorithmCatalog.GetVisible(includeLegacy: false);
        Assert.Equal(4, defaultVisible.Count);
        Assert.DoesNotContain(defaultVisible, a => a.IsLegacy);

        var rand1v = AlgorithmCatalog.GetById("rand1v");
        Assert.Equal("난수 1회 + 빠른 샘플 검증", rand1v.DisplayName);
        Assert.Equal(VerifyMode.Sample, rand1v.Passes[0].VerifyMode);

        var allVisible = AlgorithmCatalog.GetVisible(includeLegacy: true);
        Assert.Equal(6, allVisible.Count);
    }

    [Fact]
    public void Dod3_HasZeroOneRandomAndVerifiesLastPass()
    {
        var dod = AlgorithmCatalog.GetById("dod3");
        Assert.Equal(3, dod.PassCount);
        Assert.False(dod.Passes[0].Verify);
        Assert.False(dod.Passes[1].Verify);
        Assert.True(dod.Passes[2].Verify);
        Assert.Equal(PassKind.Constant, dod.Passes[0].Kind);
        Assert.Equal((byte)0x00, dod.Passes[0].ConstantBytes![0]);
        Assert.Equal((byte)0xFF, dod.Passes[1].ConstantBytes![0]);
        Assert.Equal(PassKind.Random, dod.Passes[2].Kind);
    }

    [Fact]
    public void Gutmann35_Has35Passes_4Random27Fixed4Random()
    {
        var gut = AlgorithmCatalog.GetById("gut35");
        Assert.Equal(35, gut.PassCount);
        Assert.True(gut.IsLegacy);

        for (int i = 0; i < 4; i++)
            Assert.Equal(PassKind.Random, gut.Passes[i].Kind);

        for (int i = 4; i < 31; i++)
            Assert.Equal(PassKind.Constant, gut.Passes[i].Kind);

        for (int i = 31; i < 35; i++)
            Assert.Equal(PassKind.Random, gut.Passes[i].Kind);

        // Verify passes 5..7 (0-indexed 4..6) and 29..31 (0-indexed 28..30)
        Assert.Equal(new byte[] { 0x55 }, gut.Passes[4].ConstantBytes);
        Assert.Equal(new byte[] { 0xAA }, gut.Passes[5].ConstantBytes);
        Assert.Equal(new byte[] { 0x92, 0x49, 0x24 }, gut.Passes[6].ConstantBytes);
        Assert.Equal(new byte[] { 0x6D, 0xB6, 0xDB }, gut.Passes[28].ConstantBytes);
        Assert.Equal(new byte[] { 0xB6, 0xDB, 0x6D }, gut.Passes[29].ConstantBytes);
        Assert.Equal(new byte[] { 0xDB, 0x6D, 0xB6 }, gut.Passes[30].ConstantBytes);
    }
}

