using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Files;
using DropWipe.Core.Interop;
using DropWipe.Core.Jobs;
using DropWipe.Core.Patterns;
using DropWipe.Core.Settings;
using Microsoft.Win32.SafeHandles;

namespace DropWipe.Core.Drives;

/// <summary>
/// Free-space and NTFS MFT empty-record wiping engine (section 8.3).
/// </summary>
public sealed class FreeSpaceWiper
{
    public const string TempFolderName = "~DropWipe.tmp";
    public const long MaxFillFileSize = 1024L * 1024 * 1024; // 1 GB per file (FAT32 safe, fast cancel cleanup)
    private const int AlignedChunkSize = 4 * 1024 * 1024; // 4 MB

    /// <summary>
    /// Cleans up leftover ~DropWipe.tmp folders across all ready local fixed and removable drives (FR-28).
    /// </summary>
    public static void CleanupLeftoverTempFolders()
    {
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady)
                continue;

            try
            {
                string tmp = Path.Combine(drive.RootDirectory.FullName, TempFolderName);
                if (Directory.Exists(tmp))
                {
                    DeleteDirectoryTree(tmp);
                }
            }
            catch
            {
                // Ignore drives we cannot clean at startup.
            }
        }
    }

    public async Task<WipeResult> WipeDrivesAsync(
        IReadOnlyList<DriveTargetInfo> drives,
        WipeAlgorithm configuredAlgorithm,
        AppSettings settings,
        IProgress<WipeProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var issues = new List<WipeItemIssue>();
        var speedTracker = new SpeedTracker();

        long reserveBytes = settings.SystemDriveReserveGb * 1024L * 1024L * 1024L;
        var drivePlans = new List<(DriveTargetInfo Drive, WipeAlgorithm Alg, long TargetPerPass, long TotalWorkBytes)>();
        var states = new Dictionary<string, (DriveItemRunState State, double Percent, TimeSpan? Elapsed)>(StringComparer.OrdinalIgnoreCase);

        long grandTotalBytes = 0;
        foreach (var d in drives)
        {
            WipeAlgorithm effAlg = settings.LimitSsdToSinglePass && d.MediaType == DriveMediaType.Ssd && configuredAlgorithm.PassCount > 1
                ? AlgorithmCatalog.Random1
                : configuredAlgorithm;

            long target = d.IsSystemDrive ? Math.Max(0, d.AvailableFreeBytes - reserveBytes) : d.AvailableFreeBytes;
            long totalWork = target * effAlg.PassCount;
            drivePlans.Add((d, effAlg, target, totalWork));
            states[d.RootPath] = (DriveItemRunState.Pending, 0, null);
            grandTotalBytes += totalWork;
        }

        long grandBytesProcessed = 0;
        int succeeded = 0;
        int failed = 0;
        int notices = 0;
        int completedDrives = 0;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string currentDriveLabel = drives.Count > 0 ? drives[0].DriveLetter : "";
        int currentPass = 1;
        int currentTotalPasses = 1;
        double currentDrivePct = 0;

        void EmitProgress()
        {
            if (progress is null) return;
            long processed = Interlocked.Read(ref grandBytesProcessed);
            var (bps, eta) = speedTracker.Update(sw.ElapsedMilliseconds, processed, grandTotalBytes);
            var snapshot = new Dictionary<string, (DriveItemRunState, double, TimeSpan?)>(states, StringComparer.OrdinalIgnoreCase);

            progress.Report(new WipeProgress(
                Mode: WipeMode.Drive,
                CompletedItems: completedDrives,
                TotalItems: drivePlans.Count,
                BytesProcessed: processed,
                TotalBytes: grandTotalBytes,
                BytesPerSecond: bps,
                EstimatedRemaining: eta,
                CurrentItemName: currentDriveLabel,
                CurrentPass: currentPass,
                TotalPasses: currentTotalPasses,
                CurrentDrivePercent: currentDrivePct,
                CurrentDriveRoot: currentDriveLabel,
                DriveStates: snapshot));
        }

        Task progressTask = Task.Run(async () =>
        {
            try
            {
                while (await timer.WaitForNextTickAsync(timerCts.Token).ConfigureAwait(false))
                {
                    EmitProgress();
                }
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);

        try
        {
            await Task.Run(() =>
            {
                foreach (var plan in drivePlans)
                {
                    if (ct.IsCancellationRequested)
                    {
                        states[plan.Drive.RootPath] = (DriveItemRunState.Cancelled, 0, null);
                        continue;
                    }

                    var driveSw = Stopwatch.StartNew();
                    currentDriveLabel = plan.Drive.DriveLetter;
                    currentTotalPasses = plan.Alg.PassCount;
                    currentPass = 1;
                    currentDrivePct = 0;
                    states[plan.Drive.RootPath] = (DriveItemRunState.Wiping, 0, null);

                    var result = WipeSingleDrive(
                        plan.Drive,
                        plan.Alg,
                        plan.TargetPerPass,
                        reserveBytes,
                        settings,
                        bytesDelta =>
                        {
                            Interlocked.Add(ref grandBytesProcessed, bytesDelta);
                        },
                        (passNum, drivePct) =>
                        {
                            currentPass = passNum;
                            currentDrivePct = drivePct;
                            states[plan.Drive.RootPath] = (DriveItemRunState.Wiping, drivePct, driveSw.Elapsed);
                        },
                        ct);

                    driveSw.Stop();

                    if (ct.IsCancellationRequested)
                    {
                        states[plan.Drive.RootPath] = (DriveItemRunState.Cancelled, currentDrivePct, driveSw.Elapsed);
                    }
                    else if (result.HardFailure != FailureReason.None)
                    {
                        failed++;
                        states[plan.Drive.RootPath] = (DriveItemRunState.Failed, currentDrivePct, driveSw.Elapsed);
                        issues.Add(new WipeItemIssue(
                            plan.Drive.RootPath,
                            plan.Drive.DriveLetter,
                            result.HardFailure,
                            FailureReasonMessages.ToUserMessage(result.HardFailure),
                            IsHardFailure: true));
                    }
                    else
                    {
                        succeeded++;
                        states[plan.Drive.RootPath] = (DriveItemRunState.Completed, 100, driveSw.Elapsed);
                        foreach (var notice in result.Notices)
                        {
                            notices++;
                            issues.Add(new WipeItemIssue(
                                plan.Drive.RootPath,
                                plan.Drive.DriveLetter,
                                notice,
                                FailureReasonMessages.ToUserMessage(notice),
                                IsHardFailure: false));
                        }
                    }

                    completedDrives++;
                    EmitProgress();
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            timerCts.Cancel();
            try { await progressTask.ConfigureAwait(false); } catch { }
            EmitProgress();
            sw.Stop();
        }

        return new WipeResult(
            SucceededCount: succeeded,
            FailedCount: failed,
            NoticeCount: notices,
            TotalBytesProcessed: Interlocked.Read(ref grandBytesProcessed),
            Elapsed: sw.Elapsed,
            WasCancelled: ct.IsCancellationRequested,
            Issues: issues);
    }

    private unsafe (FailureReason HardFailure, List<FailureReason> Notices) WipeSingleDrive(
        DriveTargetInfo drive,
        WipeAlgorithm algorithm,
        long targetBytesPerPass,
        long reserveBytes,
        AppSettings settings,
        Action<long> onBytesWritten,
        Action<int, double> onDriveProgress,
        CancellationToken ct)
    {
        var notices = new List<FailureReason>();
        if (drive.IsQuotaLimited)
            notices.Add(FailureReason.QuotaLimited);

        string tempDir = Path.Combine(drive.RootPath, TempFolderName);
        try
        {
            Directory.CreateDirectory(tempDir);
            Win32Kernel.SetFileAttributesW(
                tempDir,
                Win32Kernel.FILE_ATTRIBUTE_HIDDEN | Win32Kernel.FILE_ATTRIBUTE_NOT_CONTENT_INDEXED);
            TryDisableCompression(tempDir);
        }
        catch (UnauthorizedAccessException)
        {
            return (FailureReason.AccessDenied, notices);
        }
        catch
        {
            return (FailureReason.DiskError, notices);
        }

        uint clusterSize = GetClusterSize(drive.RootPath);
        var createdFiles = new List<(string Path, long Length)>();
        long totalTargetAllPasses = Math.Max(1, targetBytesPerPass * algorithm.PassCount);
        long driveBytesWritten = 0;

        byte* alignedBuf = (byte*)NativeMemory.AlignedAlloc(AlignedChunkSize, 4096);
        try
        {
            // Pass 1: Create and fill 1 GB files + tail gap
            using (IPatternSource pass1Pattern = algorithm.Passes[0].CreatePatternSource())
            {
                long remaining = targetBytesPerPass;
                int fileIndex = 0;
                bool diskFull = false;

                while (!ct.IsCancellationRequested && !diskFull && remaining >= AlignedChunkSize)
                {
                    string filePath = Path.Combine(tempDir, $"wipe_{fileIndex:D4}.dat");
                    long plannedSize = Math.Min(MaxFillFileSize, (remaining / AlignedChunkSize) * AlignedChunkSize);
                    if (plannedSize <= 0) break;

                    long written = WriteFillFileNoBuffering(
                        filePath,
                        plannedSize,
                        pass1Pattern,
                        alignedBuf,
                        delta =>
                        {
                            driveBytesWritten += delta;
                            onBytesWritten(delta);
                            onDriveProgress(1, Math.Clamp(driveBytesWritten * 100.0 / totalTargetAllPasses, 0, 100));
                        },
                        out diskFull,
                        out FailureReason err,
                        ct);

                    if (written > 0)
                        createdFiles.Add((filePath, written));
                    else if (File.Exists(filePath))
                        TryDeleteFile(filePath);

                    if (err != FailureReason.None)
                        return (err, notices);

                    remaining -= written;
                    fileIndex++;

                    // If system drive reserve is enabled, check live free space so we don't dip under reserve
                    if (drive.IsSystemDrive && reserveBytes > 0)
                    {
                        if (Win32Kernel.GetDiskFreeSpaceExW(drive.RootPath, out ulong liveFree, out _, out _))
                        {
                            long liveAvail = (long)Math.Min(liveFree, (ulong)long.MaxValue);
                            remaining = Math.Min(remaining, Math.Max(0, liveAvail - reserveBytes));
                        }
                    }
                }

                // Step 4: Fill remaining gap (4 MB -> 64 KB -> cluster size) if not keeping a reserve on system drive
                bool shouldFillGap = !ct.IsCancellationRequested &&
                                     (!drive.IsSystemDrive || reserveBytes == 0) &&
                                     !diskFull;

                if (shouldFillGap || (!ct.IsCancellationRequested && remaining > 0 && remaining < AlignedChunkSize))
                {
                    string tailPath = Path.Combine(tempDir, "wipe_tail.dat");
                    long tailCap = (drive.IsSystemDrive && reserveBytes > 0) ? remaining : AlignedChunkSize * 4L;
                    long tailWritten = WriteTailFile(
                        tailPath,
                        tailCap,
                        clusterSize,
                        pass1Pattern,
                        alignedBuf,
                        enforceCap: drive.IsSystemDrive && reserveBytes > 0,
                        delta =>
                        {
                            driveBytesWritten += delta;
                            onBytesWritten(delta);
                            onDriveProgress(1, Math.Clamp(driveBytesWritten * 100.0 / totalTargetAllPasses, 0, 100));
                        },
                        ct);

                    if (tailWritten > 0)
                        createdFiles.Add((tailPath, tailWritten));
                    else if (File.Exists(tailPath))
                        TryDeleteFile(tailPath);
                }

                // Verify pass 1 if requested
                if (algorithm.Passes[0].Verify && !ct.IsCancellationRequested)
                {
                    if (!VerifyFiles(createdFiles, pass1Pattern, alignedBuf, algorithm.Passes[0].VerifyMode, ct))
                        return (FailureReason.VerificationFailed, notices);
                }
            }

            // Step 5: NTFS MFT free record cleanup (before deleting fill files, or using small files)
            if (!ct.IsCancellationRequested &&
                settings.CleanMftFreeRecords &&
                string.Equals(drive.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                CleanMftRecords(tempDir, drive.RootPath, drive.IsSystemDrive ? reserveBytes : 0, ct);
            }

            // Step 6: Pass 2..N in-place overwrite of created fill files
            for (int passIdx = 1; passIdx < algorithm.Passes.Count; passIdx++)
            {
                if (ct.IsCancellationRequested) break;

                PassSpec pass = algorithm.Passes[passIdx];
                using IPatternSource pattern = pass.CreatePatternSource();

                foreach (var (filePath, length) in createdFiles)
                {
                    if (ct.IsCancellationRequested) break;

                    if (!OverwriteExistingFile(
                        filePath,
                        length,
                        pattern,
                        alignedBuf,
                        delta =>
                        {
                            driveBytesWritten += delta;
                            onBytesWritten(delta);
                            onDriveProgress(passIdx + 1, Math.Clamp(driveBytesWritten * 100.0 / totalTargetAllPasses, 0, 100));
                        },
                        ct))
                    {
                        return (FailureReason.DiskError, notices);
                    }
                }

                if (pass.Verify && !ct.IsCancellationRequested)
                {
                    if (!VerifyFiles(createdFiles, pattern, alignedBuf, pass.VerifyMode, ct))
                        return (FailureReason.VerificationFailed, notices);
                }
            }

            // Step 7: Optional TRIM / Deallocate before deleting fill files & volume ReTrim
            if (settings.TrimAfterDriveWipe && !ct.IsCancellationRequested)
            {
                foreach (var (filePath, length) in createdFiles)
                {
                    TryFileLevelTrim(filePath, length);
                }
            }

            return (FailureReason.None, notices);
        }
        finally
        {
            NativeMemory.AlignedFree(alignedBuf);
            DeleteDirectoryTree(tempDir);

            if (settings.TrimAfterDriveWipe && !ct.IsCancellationRequested)
            {
                TryVolumeReTrimIfElevated(drive.DriveLetter);
            }
        }
    }

    private static unsafe long WriteFillFileNoBuffering(
        string filePath,
        long targetSize,
        IPatternSource pattern,
        byte* alignedBuf,
        Action<long> onChunk,
        out bool hitDiskFull,
        out FailureReason error,
        CancellationToken ct)
    {
        hitDiskFull = false;
        error = FailureReason.None;

        using SafeFileHandle handle = Win32Kernel.CreateFileW(
            filePath,
            Win32Kernel.GENERIC_WRITE,
            Win32Kernel.FILE_SHARE_NONE,
            nint.Zero,
            Win32Kernel.CREATE_ALWAYS,
            Win32Kernel.FILE_FLAG_NO_BUFFERING | Win32Kernel.FILE_FLAG_WRITE_THROUGH | Win32Kernel.FILE_FLAG_SEQUENTIAL_SCAN,
            nint.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            if (err is Win32Kernel.ERROR_DISK_FULL or Win32Kernel.ERROR_HANDLE_DISK_FULL)
            {
                hitDiskFull = true;
                return 0;
            }
            error = err == Win32Kernel.ERROR_ACCESS_DENIED ? FailureReason.AccessDenied : FailureReason.DiskError;
            return 0;
        }

        long offset = 0;
        while (offset < targetSize && !ct.IsCancellationRequested)
        {
            int chunk = (int)Math.Min(AlignedChunkSize, targetSize - offset);
            // Round chunk down to 4096 alignment if needed for NO_BUFFERING
            chunk = (chunk / 4096) * 4096;
            if (chunk == 0) break;

            pattern.Fill(new Span<byte>(alignedBuf, chunk), offset);
            if (!Win32Kernel.WriteFile(handle, alignedBuf, (uint)chunk, out uint written, nint.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err is Win32Kernel.ERROR_DISK_FULL or Win32Kernel.ERROR_HANDLE_DISK_FULL)
                {
                    hitDiskFull = true;
                    break;
                }
                error = FailureReason.DiskError;
                return offset;
            }

            offset += written;
            onChunk(written);
            if (written < (uint)chunk)
            {
                hitDiskFull = true;
                break;
            }
        }

        Win32Kernel.FlushFileBuffers(handle);
        return offset;
    }

    private static unsafe long WriteTailFile(
        string filePath,
        long capBytes,
        uint clusterSize,
        IPatternSource pattern,
        byte* buf,
        bool enforceCap,
        Action<long> onChunk,
        CancellationToken ct)
    {
        using SafeFileHandle handle = Win32Kernel.CreateFileW(
            filePath,
            Win32Kernel.GENERIC_WRITE,
            Win32Kernel.FILE_SHARE_NONE,
            nint.Zero,
            Win32Kernel.CREATE_ALWAYS,
            Win32Kernel.FILE_FLAG_WRITE_THROUGH,
            nint.Zero);

        if (handle.IsInvalid) return 0;

        int[] blockSizes = [AlignedChunkSize, 64 * 1024, (int)Math.Max(512, clusterSize), 512];
        long offset = 0;

        foreach (int blockSize in blockSizes)
        {
            while (!ct.IsCancellationRequested)
            {
                if (enforceCap && offset >= capBytes)
                    goto done;

                int toWrite = enforceCap ? (int)Math.Min(blockSize, capBytes - offset) : blockSize;
                if (toWrite <= 0) break;

                pattern.Fill(new Span<byte>(buf, toWrite), offset);
                if (!Win32Kernel.WriteFile(handle, buf, (uint)toWrite, out uint written, nint.Zero) || written == 0)
                {
                    // Shrink block size on disk full
                    break;
                }

                offset += written;
                onChunk(written);

                if (written < (uint)toWrite)
                    break;
            }
        }

    done:
        Win32Kernel.FlushFileBuffers(handle);
        return offset;
    }

    private static unsafe bool OverwriteExistingFile(
        string filePath,
        long length,
        IPatternSource pattern,
        byte* buf,
        Action<long> onChunk,
        CancellationToken ct)
    {
        using SafeFileHandle handle = Win32Kernel.CreateFileW(
            filePath,
            Win32Kernel.GENERIC_WRITE,
            Win32Kernel.FILE_SHARE_NONE,
            nint.Zero,
            Win32Kernel.OPEN_EXISTING,
            Win32Kernel.FILE_FLAG_WRITE_THROUGH | Win32Kernel.FILE_FLAG_SEQUENTIAL_SCAN,
            nint.Zero);

        if (handle.IsInvalid) return false;

        long offset = 0;
        while (offset < length && !ct.IsCancellationRequested)
        {
            int chunk = (int)Math.Min(AlignedChunkSize, length - offset);
            pattern.Fill(new Span<byte>(buf, chunk), offset);

            int writtenTotal = 0;
            while (writtenTotal < chunk)
            {
                if (!Win32Kernel.WriteFile(handle, buf + writtenTotal, (uint)(chunk - writtenTotal), out uint written, nint.Zero) || written == 0)
                    return false;
                writtenTotal += (int)written;
            }

            offset += chunk;
            onChunk(chunk);
        }

        return Win32Kernel.FlushFileBuffers(handle);
    }

    private static unsafe bool VerifyFiles(
        IReadOnlyList<(string Path, long Length)> files,
        IPatternSource pattern,
        byte* readBuf,
        VerifyMode verifyMode,
        CancellationToken ct)
    {
        byte* expectedBuf = (byte*)NativeMemory.AlignedAlloc(AlignedChunkSize, 4096);
        try
        {
            foreach (var (path, length) in files)
            {
                if (ct.IsCancellationRequested) return true;

                using SafeFileHandle handle = Win32Kernel.CreateFileW(
                    path,
                    Win32Kernel.GENERIC_READ,
                    Win32Kernel.FILE_SHARE_READ,
                    nint.Zero,
                    Win32Kernel.OPEN_EXISTING,
                    Win32Kernel.FILE_FLAG_SEQUENTIAL_SCAN,
                    nint.Zero);

                if (handle.IsInvalid) return false;

                if (verifyMode == VerifyMode.Full)
                {
                    long offset = 0;
                    while (offset < length && !ct.IsCancellationRequested)
                    {
                        int chunk = (int)Math.Min(AlignedChunkSize, length - offset);
                        if (!VerifyFileRange(handle, readBuf, expectedBuf, pattern, offset, chunk))
                            return false;
                        offset += chunk;
                    }
                }
                else if (verifyMode == VerifyMode.Sample)
                {
                    foreach (var (sampleOffset, sampleLen) in SampleVerificationHelper.GetSampleRanges(length))
                    {
                        if (ct.IsCancellationRequested) return true;
                        if (!VerifyFileRange(handle, readBuf, expectedBuf, pattern, sampleOffset, sampleLen))
                            return false;
                    }
                }
            }
            return true;
        }
        finally
        {
            NativeMemory.AlignedFree(expectedBuf);
        }
    }

    private static unsafe bool VerifyFileRange(
        SafeFileHandle handle,
        byte* readBuf,
        byte* expectedBuf,
        IPatternSource pattern,
        long offset,
        int length)
    {
        if (!Win32Kernel.SetFilePointerEx(handle, offset, out _, Win32Kernel.FILE_BEGIN))
            return false;

        int readTotal = 0;
        while (readTotal < length)
        {
            if (!Win32Kernel.ReadFile(handle, readBuf + readTotal, (uint)(length - readTotal), out uint read, nint.Zero) || read == 0)
                return false;
            readTotal += (int)read;
        }

        var expected = new Span<byte>(expectedBuf, length);
        pattern.Fill(expected, offset);
        return new ReadOnlySpan<byte>(readBuf, length).SequenceEqual(expected);
    }

    private static unsafe void TryFileLevelTrim(string filePath, long length)
    {
        if (length <= 0) return;
        try
        {
            using var handle = Win32Kernel.CreateFileW(
                filePath,
                Win32Kernel.GENERIC_READ | Win32Kernel.GENERIC_WRITE,
                Win32Kernel.FILE_SHARE_NONE,
                nint.Zero,
                Win32Kernel.OPEN_EXISTING,
                0,
                nint.Zero);

            if (handle.IsInvalid) return;

            var trim = new Win32Kernel.FILE_LEVEL_TRIM
            {
                Key = 0,
                NumRanges = 1,
                Range0 = new Win32Kernel.FILE_LEVEL_TRIM_RANGE
                {
                    Offset = 0,
                    Length = (ulong)length
                }
            };

            Win32Kernel.FILE_LEVEL_TRIM_OUTPUT output = default;
            Win32Kernel.DeviceIoControl(
                handle,
                Win32Kernel.FSCTL_FILE_LEVEL_TRIM,
                (nint)(&trim),
                (uint)sizeof(Win32Kernel.FILE_LEVEL_TRIM),
                (nint)(&output),
                (uint)sizeof(Win32Kernel.FILE_LEVEL_TRIM_OUTPUT),
                out _,
                nint.Zero);
        }
        catch
        {
            // Ignore unsupported TRIM devices/filesystems.
        }
    }

    private static void TryVolumeReTrimIfElevated(string driveLetter)
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(id);
            if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
                return;

            string letter = driveLetter.TrimEnd('\\');
            if (letter.Length != 2 || letter[1] != ':') return;

            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "defrag.exe",
                Arguments = $"{letter} /L",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(15_000);
        }
        catch
        {
            // Best-effort TRIM must never break cleanup.
        }
    }

    private static unsafe void CleanMftRecords(string tempDir, string driveRoot, long reserveBytes, CancellationToken ct)
    {
        string mftDir = Path.Combine(tempDir, "mft");
        Directory.CreateDirectory(mftDir);

        // Resident MFT record data (~512 bytes) + long random name overwrites deleted MFT entries.
        byte[] payload = RandomNumberGenerator.GetBytes(512);
        const int maxFilesWhenReserved = 20_000;

        for (int i = 0; !ct.IsCancellationRequested; i++)
        {
            if (reserveBytes > 0)
            {
                if (i >= maxFilesWhenReserved) break;
                if ((i & 0xFF) == 0 &&
                    Win32Kernel.GetDiskFreeSpaceExW(driveRoot, out ulong freeAvail, out _, out _) &&
                    (long)freeAvail <= reserveBytes)
                {
                    break;
                }
            }

            string randomName = $"{Convert.ToHexString(RandomNumberGenerator.GetBytes(24))}_{i}.mft";
            string filePath = Path.Combine(mftDir, randomName);

            using SafeFileHandle handle = Win32Kernel.CreateFileW(
                filePath,
                Win32Kernel.GENERIC_WRITE,
                Win32Kernel.FILE_SHARE_NONE,
                nint.Zero,
                Win32Kernel.CREATE_NEW,
                Win32Kernel.FILE_ATTRIBUTE_NORMAL,
                nint.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                if (err is Win32Kernel.ERROR_DISK_FULL or Win32Kernel.ERROR_HANDLE_DISK_FULL or Win32Kernel.ERROR_ACCESS_DENIED)
                    break;
                continue;
            }

            fixed (byte* p = payload)
            {
                if (!Win32Kernel.WriteFile(handle, p, (uint)payload.Length, out _, nint.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err is Win32Kernel.ERROR_DISK_FULL or Win32Kernel.ERROR_HANDLE_DISK_FULL)
                        break;
                }
            }
        }
    }

    private static unsafe void TryDisableCompression(string folderPath)
    {
        using var handle = Win32Kernel.CreateFileW(
            folderPath,
            Win32Kernel.GENERIC_READ | Win32Kernel.GENERIC_WRITE,
            Win32Kernel.FILE_SHARE_READ | Win32Kernel.FILE_SHARE_WRITE,
            nint.Zero,
            Win32Kernel.OPEN_EXISTING,
            Win32Kernel.FILE_FLAG_BACKUP_SEMANTICS,
            nint.Zero);

        if (handle.IsInvalid) return;

        ushort compressionState = Win32Kernel.COMPRESSION_FORMAT_NONE;
        Win32Kernel.DeviceIoControl(
            handle,
            Win32Kernel.FSCTL_SET_COMPRESSION,
            (nint)(&compressionState),
            sizeof(ushort),
            nint.Zero,
            0,
            out _,
            nint.Zero);
    }

    private static uint GetClusterSize(string rootPath)
    {
        if (Win32Kernel.GetDiskFreeSpaceW(rootPath, out uint spc, out uint bps, out _, out _) && spc > 0 && bps > 0)
            return spc * bps;
        return 4096;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            Win32Kernel.SetFileAttributesW(path, Win32Kernel.FILE_ATTRIBUTE_NORMAL);
            Win32Kernel.DeleteFileW(path);
        }
        catch { }
    }

    internal static void DeleteDirectoryTree(string dir)
    {
        if (!Directory.Exists(dir)) return;

        try
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                TryDeleteFile(file);
            }

            foreach (string sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(s => s.Length))
            {
                try
                {
                    Win32Kernel.SetFileAttributesW(sub, Win32Kernel.FILE_ATTRIBUTE_NORMAL);
                    Directory.Delete(sub, recursive: false);
                }
                catch { }
            }

            Win32Kernel.SetFileAttributesW(dir, Win32Kernel.FILE_ATTRIBUTE_NORMAL);
            Directory.Delete(dir, recursive: true);
        }
        catch { }
    }
}

