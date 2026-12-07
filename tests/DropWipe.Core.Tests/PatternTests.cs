using System.Security.Cryptography;
using DropWipe.Core.Patterns;
using Xunit;

namespace DropWipe.Core.Tests;

public class PatternTests
{
    [Fact]
    public void AesCtrPattern_MatchesNistSp800_38A_Aes256Ctr_Vector()
    {
        // NIST SP 800-38A Section F.5.5 (CTR-AES256.Encrypt)
        byte[] key = Convert.FromHexString("603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4");
        byte[] iv = Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");

        byte[] p1 = Convert.FromHexString("6bc1bee22e409f96e93d7e117393172a");
        byte[] c1 = Convert.FromHexString("601ec313775789a5b7a7f504bbf3d228");
        byte[] p2 = Convert.FromHexString("ae2d8a571e03ac9c9eb76fac45af8e51");
        byte[] c2 = Convert.FromHexString("f443e3ca4d62b59aca84e990cacaf5c5");
        byte[] p3 = Convert.FromHexString("30c81c46a35ce411e5fbc1191a0a52ef");
        byte[] c3 = Convert.FromHexString("2b0930daa23de94ce87017ba2d84988d");

        byte[] expected = new byte[48];
        for (int i = 0; i < 16; i++)
        {
            expected[i] = (byte)(p1[i] ^ c1[i]);
            expected[16 + i] = (byte)(p2[i] ^ c2[i]);
            expected[32 + i] = (byte)(p3[i] ^ c3[i]);
        }

        using var pattern = new AesCtrPattern(key, iv);
        byte[] actual = new byte[48];
        pattern.Fill(actual, 0);

        Assert.Equal(expected, actual);

        // Unaligned offset check: reading starting at offset 7 should match expected[7..]
        byte[] unaligned = new byte[30];
        pattern.Fill(unaligned, 7);
        Assert.Equal(expected[7..37], unaligned);
    }

    [Fact]
    public void AesCtrPattern_SameKeyAndOffset_ProducesIdenticalOutputAcrossChunks()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] iv = RandomNumberGenerator.GetBytes(16);

        using var p1 = new AesCtrPattern(key, iv);
        using var p2 = new AesCtrPattern(key, iv);

        byte[] full = new byte[100_000];
        p1.Fill(full, 0);

        byte[] partA = new byte[33_333];
        byte[] partB = new byte[66_667];
        p2.Fill(partA, 0);
        p2.Fill(partB, 33_333);

        Assert.Equal(full[..33_333], partA);
        Assert.Equal(full[33_333..], partB);
    }

    [Fact]
    public void ConstantPattern_SingleAndThreeBytePatterns_AlignCorrectlyAcrossTileBoundary()
    {
        using var zeros = new ConstantPattern(0x00);
        byte[] buf = new byte[5000];
        buf.AsSpan().Fill(0xAA);
        zeros.Fill(buf, 0);
        Assert.All(buf, b => Assert.Equal(0x00, b));

        using var tri = new ConstantPattern(0x92, 0x49, 0x24);
        byte[] triBuf = new byte[9000];
        tri.Fill(triBuf, 5); // offset 5 -> 5 % 3 == 2 => starts with 0x24, 0x92, 0x49...

        byte[] expectedSeq = [0x92, 0x49, 0x24];
        for (int i = 0; i < triBuf.Length; i++)
        {
            Assert.Equal(expectedSeq[(5 + i) % 3], triBuf[i]);
        }
    }
}

