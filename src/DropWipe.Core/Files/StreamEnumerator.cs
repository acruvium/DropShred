using DropWipe.Core.Interop;

namespace DropWipe.Core.Files;

public sealed record AlternateStreamInfo(string StreamName, long Size);

/// <summary>
/// Enumerates NTFS Alternate Data Streams (ADS) on a file via FindFirstStreamW / FindNextStreamW.
/// </summary>
public static class StreamEnumerator
{
    private static readonly nint InvalidHandle = new(-1);

    public static unsafe IReadOnlyList<AlternateStreamInfo> GetAlternateDataStreams(string extendedFilePath)
    {
        var result = new List<AlternateStreamInfo>();
        nint handle = Win32Kernel.FindFirstStreamW(
            extendedFilePath,
            0, // FindStreamInfoStandard
            out var data,
            0);

        if (handle == InvalidHandle || handle == nint.Zero)
            return result;

        try
        {
            do
            {
                string name = new(data.cStreamName);
                // Skip the default unnamed data stream "::$DATA"
                if (!string.IsNullOrEmpty(name) &&
                    !string.Equals(name, "::$DATA", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new AlternateStreamInfo(name, data.StreamSize));
                }
            }
            while (Win32Kernel.FindNextStreamW(handle, out data));
        }
        finally
        {
            Win32Kernel.FindClose(handle);
        }

        return result;
    }
}

