using DropWipe.Core.Interop;
using DropWipe.Core.Localization;

namespace DropWipe.Core.Drives;

public sealed record DriveTargetInfo(
    string RootPath,
    string DriveLetter,
    string VolumeLabel,
    string FileSystem,
    DriveMediaType MediaType,
    long AvailableFreeBytes,
    long TotalFreeBytes,
    bool IsSystemDrive,
    bool IsQuotaLimited)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(VolumeLabel) ? AppLocalizer.GetDefaultVolumeLabel() : VolumeLabel;

    public string MediaTypeLabel => AppLocalizer.GetMediaTypeLabel(MediaType);

    public string FormattedFreeSpace => FormatBytes(AvailableFreeBytes);

    public static string FormatBytes(long bytes)
    {
        const double KB = 1024.0;
        const double MB = KB * 1024.0;
        const double GB = MB * 1024.0;
        const double TB = GB * 1024.0;

        if (bytes >= TB) return $"{bytes / TB:0.#} TB";
        if (bytes >= GB) return $"{bytes / GB:0.#} GB";
        if (bytes >= MB) return $"{bytes / MB:0.#} MB";
        if (bytes >= KB) return $"{bytes / KB:0.#} KB";
        return $"{bytes} B";
    }
}

/// <summary>
/// Enumerates eligible local fixed and removable drives, excluding network, optical, unready/locked, and read-only volumes (FR-20).
/// </summary>
public static class DriveCatalog
{
    public static unsafe IReadOnlyList<DriveTargetInfo> GetEligibleDrives()
    {
        string? sysRoot = Path.GetPathRoot(Environment.SystemDirectory);
        var list = new List<DriveTargetInfo>();
        char* volNameBuf = stackalloc char[261];
        char* fsNameBuf = stackalloc char[64];

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
                continue;

            if (!drive.IsReady)
                continue;

            try
            {
                string root = drive.RootDirectory.FullName;

                if (!Win32Kernel.GetVolumeInformationW(
                    root,
                    volNameBuf, 261,
                    out _, out _, out uint fsFlags,
                    fsNameBuf, 64))
                {
                    continue;
                }

                if ((fsFlags & Win32Kernel.FILE_READ_ONLY_VOLUME) != 0)
                    continue;

                if (!Win32Kernel.GetDiskFreeSpaceExW(
                    root,
                    out ulong freeAvail,
                    out _,
                    out ulong totalFree))
                {
                    continue;
                }

                string label = new(volNameBuf);
                string fs = new(fsNameBuf);
                string letter = root.Length >= 2 ? root[..2] : root;
                DriveMediaType mediaType = MediaTypeProbe.Probe(root, drive.DriveType);
                bool isSystem = !string.IsNullOrEmpty(sysRoot) &&
                    string.Equals(root, sysRoot, StringComparison.OrdinalIgnoreCase);

                list.Add(new DriveTargetInfo(
                    RootPath: root,
                    DriveLetter: letter,
                    VolumeLabel: label,
                    FileSystem: fs,
                    MediaType: mediaType,
                    AvailableFreeBytes: (long)Math.Min(freeAvail, (ulong)long.MaxValue),
                    TotalFreeBytes: (long)Math.Min(totalFree, (ulong)long.MaxValue),
                    IsSystemDrive: isSystem,
                    IsQuotaLimited: freeAvail < totalFree));
            }
            catch
            {
                // Skip inaccessible or unready volumes (e.g., locked BitLocker).
            }
        }

        return list;
    }
}
