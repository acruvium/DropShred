using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DropWipe.Core.Patterns;

/// <summary>
/// AES-256-CTR cryptographic keystream pattern source.
/// Supports both random per-pass keys/nonces and explicit test vectors.
/// </summary>
public sealed class AesCtrPattern : IPatternSource
{
    private const int BlockSize = 16;
    private const int KeySize = 32;
    // Process 4096 blocks (64 KB) per ECB batch for cache locality and minimal stack/heap overhead.
    private const int BatchBlocks = 4096;

    private readonly byte[] _key;
    private readonly byte[] _initialCounter;
    private readonly Aes _aes;
    private bool _disposed;

    /// <summary>
    /// Creates an <see cref="AesCtrPattern"/> with a fresh OS-CSPRNG 256-bit key and 64-bit nonce.
    /// </summary>
    public AesCtrPattern()
    {
        _key = RandomNumberGenerator.GetBytes(KeySize);
        _initialCounter = new byte[BlockSize];
        // Upper 8 bytes = random nonce, lower 8 bytes = 0 (big-endian 64-bit counter).
        RandomNumberGenerator.Fill(_initialCounter.AsSpan(0, 8));

        _aes = CreateAes(_key);
    }

    /// <summary>
    /// Creates an <see cref="AesCtrPattern"/> with an explicit 256-bit key and 16-byte initial counter block (big-endian).
    /// Useful for NIST SP 800-38A / deterministic verification tests.
    /// </summary>
    public AesCtrPattern(ReadOnlySpan<byte> key, ReadOnlySpan<byte> initialCounterBlock)
    {
        if (key.Length != KeySize)
            throw new ArgumentException($"Key must be {KeySize} bytes.", nameof(key));
        if (initialCounterBlock.Length != BlockSize)
            throw new ArgumentException($"Initial counter block must be {BlockSize} bytes.", nameof(initialCounterBlock));

        _key = key.ToArray();
        _initialCounter = initialCounterBlock.ToArray();
        _aes = CreateAes(_key);
    }

    private static Aes CreateAes(byte[] key)
    {
        var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;
        return aes;
    }

    public void Fill(Span<byte> buffer, long offset)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (buffer.IsEmpty) return;

        ulong blockIndex = (ulong)(offset / BlockSize);
        int byteInBlock = (int)(offset % BlockSize);
        int remaining = buffer.Length;
        int dstPos = 0;

        // Rent or stackalloc small scratch for counter blocks and keystream
        byte[] counterBatch = System.Buffers.ArrayPool<byte>.Shared.Rent(BatchBlocks * BlockSize);
        byte[] keystreamBatch = System.Buffers.ArrayPool<byte>.Shared.Rent(BatchBlocks * BlockSize);
        try
        {
            // Handle unaligned start offset if any
            if (byteInBlock != 0)
            {
                Span<byte> singleCounter = stackalloc byte[BlockSize];
                Span<byte> singleOut = stackalloc byte[BlockSize];
                ComputeCounterBlock(_initialCounter, blockIndex, singleCounter);
                _aes.EncryptEcb(singleCounter, singleOut, PaddingMode.None);

                int take = Math.Min(remaining, BlockSize - byteInBlock);
                singleOut.Slice(byteInBlock, take).CopyTo(buffer.Slice(dstPos, take));
                dstPos += take;
                remaining -= take;
                blockIndex++;
            }

            // Full batches
            while (remaining >= BlockSize)
            {
                int fullBlocks = Math.Min(remaining / BlockSize, BatchBlocks);
                int byteLen = fullBlocks * BlockSize;

                Span<byte> counters = counterBatch.AsSpan(0, byteLen);
                Span<byte> stream = keystreamBatch.AsSpan(0, byteLen);

                for (int i = 0; i < fullBlocks; i++)
                {
                    ComputeCounterBlock(_initialCounter, blockIndex + (ulong)i, counters.Slice(i * BlockSize, BlockSize));
                }

                _aes.EncryptEcb(counters, stream, PaddingMode.None);
                stream.CopyTo(buffer.Slice(dstPos, byteLen));

                dstPos += byteLen;
                remaining -= byteLen;
                blockIndex += (ulong)fullBlocks;
            }

            // Trailing partial block
            if (remaining > 0)
            {
                Span<byte> singleCounter = stackalloc byte[BlockSize];
                Span<byte> singleOut = stackalloc byte[BlockSize];
                ComputeCounterBlock(_initialCounter, blockIndex, singleCounter);
                _aes.EncryptEcb(singleCounter, singleOut, PaddingMode.None);

                singleOut.Slice(0, remaining).CopyTo(buffer.Slice(dstPos, remaining));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keystreamBatch);
            System.Buffers.ArrayPool<byte>.Shared.Return(counterBatch);
            System.Buffers.ArrayPool<byte>.Shared.Return(keystreamBatch);
        }
    }

    private static void ComputeCounterBlock(ReadOnlySpan<byte> initialCounter, ulong blockIndex, Span<byte> destination)
    {
        // Big-endian 128-bit addition: destination = initialCounter + blockIndex
        ulong hi = BinaryPrimitives.ReadUInt64BigEndian(initialCounter.Slice(0, 8));
        ulong lo = BinaryPrimitives.ReadUInt64BigEndian(initialCounter.Slice(8, 8));

        ulong newLo = unchecked(lo + blockIndex);
        ulong carry = newLo < lo ? 1UL : 0UL;
        ulong newHi = unchecked(hi + carry);

        BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(0, 8), newHi);
        BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(8, 8), newLo);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CryptographicOperations.ZeroMemory(_key);
        CryptographicOperations.ZeroMemory(_initialCounter);
        _aes.Dispose();
    }
}

