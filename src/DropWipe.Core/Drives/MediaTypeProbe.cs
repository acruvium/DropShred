using System.Runtime.InteropServices;
using DropWipe.Core.Interop;
using Microsoft.Win32.SafeHandles;

namespace DropWipe.Core.Drives;

public enum DriveMediaType
{
    Unknown,
    Ssd,
    Hdd,
    Usb
}

/// <summary>
/// Probes storage device properties via IOCTL_STORAGE_QUERY_PROPERTY (seek penalty, TRIM, bus type).
/// </summary>
public static class MediaTypeProbe
{
    private const uint PropertyStandardQuery = 0;
    private const uint StorageDeviceProperty = 0;
    private const uint StorageDeviceSeekPenaltyProperty = 7;
    private const uint StorageDeviceTrimProperty = 8;
    private const uint BusTypeUsb = 7;

    public static unsafe DriveMediaType Probe(string driveRoot, DriveType driveType)
    {
        if (driveType == DriveType.Removable)
            return DriveMediaType.Usb;

        string? letter = NormalizeDriveLetter(driveRoot);
        if (letter is null)
            return DriveMediaType.Unknown;

        string volumePath = $@"\\.\{letter}:";
        using SafeFileHandle handle = Win32Kernel.CreateFileW(
            volumePath,
            0, // Query attributes/properties only — works without administrator elevation
            Win32Kernel.FILE_SHARE_READ | Win32Kernel.FILE_SHARE_WRITE,
            nint.Zero,
            Win32Kernel.OPEN_EXISTING,
            0,
            nint.Zero);

        if (handle.IsInvalid)
            return DriveMediaType.Unknown;

        // 1. Check BusType for USB-attached fixed disks (external SSD/HDD over USB)
        if (QueryBusType(handle, out uint busType) && busType == BusTypeUsb)
        {
            return DriveMediaType.Usb;
        }

        // 2. Check SeekPenalty property (false => SSD/NVMe, true => rotational HDD)
        if (QuerySeekPenalty(handle, out bool incursSeekPenalty))
        {
            return incursSeekPenalty ? DriveMediaType.Hdd : DriveMediaType.Ssd;
        }

        // 3. Fallback: Check TRIM property
        if (QueryTrimEnabled(handle, out bool trimEnabled) && trimEnabled)
        {
            return DriveMediaType.Ssd;
        }

        return DriveMediaType.Unknown;
    }

    private static unsafe bool QueryBusType(SafeFileHandle handle, out uint busType)
    {
        busType = 0;
        var query = new Win32Kernel.STORAGE_PROPERTY_QUERY
        {
            PropertyId = StorageDeviceProperty,
            QueryType = PropertyStandardQuery
        };

        byte[] buffer = new byte[1024];
        fixed (byte* pBuf = buffer)
        {
            bool ok = Win32Kernel.DeviceIoControl(
                handle,
                Win32Kernel.IOCTL_STORAGE_QUERY_PROPERTY,
                (nint)(&query),
                (uint)sizeof(Win32Kernel.STORAGE_PROPERTY_QUERY),
                (nint)pBuf,
                (uint)buffer.Length,
                out uint returned,
                nint.Zero);

            if (!ok || returned < sizeof(Win32Kernel.STORAGE_DEVICE_DESCRIPTOR))
                return false;

            var desc = *(Win32Kernel.STORAGE_DEVICE_DESCRIPTOR*)pBuf;
            busType = desc.BusType;
            return true;
        }
    }

    private static unsafe bool QuerySeekPenalty(SafeFileHandle handle, out bool incursSeekPenalty)
    {
        incursSeekPenalty = false;
        var query = new Win32Kernel.STORAGE_PROPERTY_QUERY
        {
            PropertyId = StorageDeviceSeekPenaltyProperty,
            QueryType = PropertyStandardQuery
        };

        Win32Kernel.DEVICE_SEEK_PENALTY_DESCRIPTOR result = default;
        bool ok = Win32Kernel.DeviceIoControl(
            handle,
            Win32Kernel.IOCTL_STORAGE_QUERY_PROPERTY,
            (nint)(&query),
            (uint)sizeof(Win32Kernel.STORAGE_PROPERTY_QUERY),
            (nint)(&result),
            (uint)sizeof(Win32Kernel.DEVICE_SEEK_PENALTY_DESCRIPTOR),
            out uint returned,
            nint.Zero);

        if (!ok || returned < sizeof(Win32Kernel.DEVICE_SEEK_PENALTY_DESCRIPTOR))
            return false;

        incursSeekPenalty = result.IncursSeekPenalty != 0;
        return true;
    }

    private static unsafe bool QueryTrimEnabled(SafeFileHandle handle, out bool trimEnabled)
    {
        trimEnabled = false;
        var query = new Win32Kernel.STORAGE_PROPERTY_QUERY
        {
            PropertyId = StorageDeviceTrimProperty,
            QueryType = PropertyStandardQuery
        };

        Win32Kernel.DEVICE_TRIM_DESCRIPTOR result = default;
        bool ok = Win32Kernel.DeviceIoControl(
            handle,
            Win32Kernel.IOCTL_STORAGE_QUERY_PROPERTY,
            (nint)(&query),
            (uint)sizeof(Win32Kernel.STORAGE_PROPERTY_QUERY),
            (nint)(&result),
            (uint)sizeof(Win32Kernel.DEVICE_TRIM_DESCRIPTOR),
            out uint returned,
            nint.Zero);

        if (!ok || returned < sizeof(Win32Kernel.DEVICE_TRIM_DESCRIPTOR))
            return false;

        trimEnabled = result.TrimEnabled != 0;
        return true;
    }

    private static string? NormalizeDriveLetter(string driveRoot)
    {
        if (string.IsNullOrWhiteSpace(driveRoot)) return null;
        char c = char.ToUpperInvariant(driveRoot[0]);
        return c is >= 'A' and <= 'Z' ? c.ToString() : null;
    }
}

