using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Channels;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Drives;
using DropWipe.Core.Interop;
using DropWipe.Core.Jobs;
using DropWipe.Core.Patterns;
using DropWipe.Core.Settings;
using Microsoft.Win32.SafeHandles;

namespace DropWipe.Core.Files;

/// <summary>
/// File and directory secure wiping engine supporting dynamic queue additions,
/// cluster-slack coverage, ADS wiping, timestamps/rename scrubbing, and special-file rules (section 8.1-8.2).
/// </summary>
public sealed class FileWiper
{
    public const int DefaultBufferSize = 4 * 1024 * 1024; // 4 MB (spec 8.5)
    private static readonly DateTime ScrubTimestampUtc = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly nint InvalidFindHandle = new(-1);

    private readonly ConcurrentDictionary<string, (DriveMediaType MediaType, uint ClusterSize, string FileSystem)> _volumeCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Represents a live, thread-safe file wipe session where additional paths can be dropped mid-run (FR-14).
    /// </summary>
    public sealed class Session
    {
        private readonly FileWiper _wiper;
        private readonly WipeAlgorithm _configuredAlgorithm;
        private readonly AppSettings _settings;
        private readonly string? _appBaseDirOverride;
        private readonly IProgress<WipeProgress>? _progress;
        private readonly CancellationToken _ct;

        private readonly ConcurrentQueue<(string Path, bool IsDirectory, long FileSize)> _workQueue = new();
        private readonly ConcurrentBag<WipeItemIssue> _issues = [];
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private readonly SpeedTracker _speedTracker = new();
        private readonly SemaphoreSlim _signal = new(0);
        private readonly AdaptiveConcurrencyController _concurrency;

        private long _totalItems;
        private long _completedItems;
        private long _succeededCount;
        private long _failedCount;
        private long _noticeCount;
        private long _totalBytesToWrite;
        private long _bytesProcessed;
        private string _currentItemName = "";
        private int _currentPass = 1;
        private int _totalPasses = 1;
        private int _activeWorkers;
        private volatile bool _completedAdding;
        private readonly Lock _addLock = new();
        private int _activeAdders;
        private bool _closed;

        internal Session(
            FileWiper wiper,
            WipeAlgorithm algorithm,
            AppSettings settings,
            IProgress<WipeProgress>? progress,
            CancellationToken ct,
            string? appBaseDirOverride,
            IDiskIoProbe? ioProbe = null)
        {
            _wiper = wiper;
            _configuredAlgorithm = algorithm;
            _settings = settings;
            _progress = progress;
            _ct = ct;
            _appBaseDirOverride = appBaseDirOverride;
            _totalPasses = algorithm.PassCount;
            _concurrency = new AdaptiveConcurrencyController(settings.MaxConcurrentFiles, ioProbe);
        }

        /// <summary>Returns false when the session has already finished; the paths were not queued.</summary>
        public bool EnqueuePaths(IEnumerable<string> paths)
        {
            lock (_addLock)
            {
                if (_closed) return false;
                _activeAdders++;
            }

            try
            {
                foreach (string rawPath in paths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    ExpandAndEnqueue(rawPath);
                }
            }
            finally
            {
                lock (_addLock) _activeAdders--;
            }
            return true;
        }

        // Ends the session only when nothing is queued and no EnqueuePaths call is still expanding folders.
        private bool TryClose()
        {
            lock (_addLock)
            {
                if (_activeAdders > 0 || !_workQueue.IsEmpty) return false;
                _closed = true;
                return true;
            }
        }

        public void CompleteAdding()
        {
            _completedAdding = true;
            _signal.Release(8);
        }

        private void ExpandAndEnqueue(string rawPath)
        {
            if (PathGuard.IsProtectedPath(rawPath, _appBaseDirOverride))
            {
                Interlocked.Increment(ref _totalItems);
                Interlocked.Increment(ref _completedItems);
                RecordIssue(rawPath, Path.GetFileName(rawPath.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : rawPath, FailureReason.ProtectedPath);
                return;
            }

            string extPath = PathGuard.ToExtendedPath(rawPath);
            uint attrs = Win32Kernel.GetFileAttributesW(extPath);
            if (attrs == Win32Kernel.INVALID_FILE_ATTRIBUTES)
            {
                int err = Marshal.GetLastWin32Error();
                Interlocked.Increment(ref _totalItems);
                Interlocked.Increment(ref _completedItems);
                RecordIssue(rawPath, Path.GetFileName(rawPath), MapWin32Error(err, FailureReason.NotFound));
                return;
            }

            bool isDir = (attrs & Win32Kernel.FILE_ATTRIBUTE_DIRECTORY) != 0;
            bool isReparse = (attrs & Win32Kernel.FILE_ATTRIBUTE_REPARSE_POINT) != 0;

            if (isDir && !isReparse)
            {
                // Expand directory bottom-up: files/subfolders first, then directory itself.
                var postOrderDirs = new List<string>();
                CollectDirectoryItems(rawPath, extPath, postOrderDirs);
                foreach (string dir in postOrderDirs)
                {
                    EnqueueWork(dir, isDirectory: true, fileSize: 0, estimatedBytes: 0);
                }
            }
            else
            {
                var (fileSize, estBytes) = EstimateWipeBytes(extPath, attrs, isDir || isReparse);
                EnqueueWork(rawPath, isDirectory: isDir, fileSize: fileSize, estimatedBytes: estBytes);
            }
        }

        private void CollectDirectoryItems(string rawDir, string extDir, List<string> postOrderDirs)
        {
            string searchPattern = extDir.EndsWith('\\') ? extDir + "*" : extDir + "\\*";
            nint findHandle = Win32Kernel.FindFirstFileW(searchPattern, out var findData);
            if (findHandle == InvalidFindHandle || findHandle == nint.Zero)
            {
                // The contents cannot be listed, so nothing inside gets wiped: report it instead of staying silent.
                int err = Marshal.GetLastWin32Error();
                Interlocked.Increment(ref _totalItems);
                Interlocked.Increment(ref _completedItems);
                RecordIssue(rawDir, Path.GetFileName(rawDir), MapWin32Error(err, FailureReason.AccessDenied));
                return;
            }

            try
            {
                do
                {
                    string name = GetFileName(in findData);
                    if (name is "." or "..") continue;

                    string childRaw = Path.Combine(rawDir, name);
                    string childExt = PathGuard.ToExtendedPath(childRaw);
                    uint childAttrs = findData.dwFileAttributes;
                    bool childIsDir = (childAttrs & Win32Kernel.FILE_ATTRIBUTE_DIRECTORY) != 0;
                    bool childIsReparse = (childAttrs & Win32Kernel.FILE_ATTRIBUTE_REPARSE_POINT) != 0;

                    if (childIsDir && !childIsReparse)
                    {
                        CollectDirectoryItems(childRaw, childExt, postOrderDirs);
                    }
                    else
                    {
                        long size = ((long)findData.nFileSizeHigh << 32) | findData.nFileSizeLow;
                        long est = childIsDir || childIsReparse ? 0 : EstimateBytesForAlgorithm(rawDir, size, childAttrs);
                        EnqueueWork(childRaw, isDirectory: childIsDir, fileSize: childIsDir || childIsReparse ? 0 : size, estimatedBytes: est);
                    }
                }
                while (Win32Kernel.FindNextFileW(findHandle, out findData));
            }
            finally
            {
                Win32Kernel.FindClose(findHandle);
            }

            postOrderDirs.Add(rawDir);
        }

        private (long FileSize, long EstimatedBytes) EstimateWipeBytes(string extPath, uint attrs, bool skipSize)
        {
            if (skipSize) return (0, 0);
            if ((attrs & (Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_OPEN | Win32Kernel.FILE_ATTRIBUTE_OFFLINE)) != 0)
                return (0, 0);

            try
            {
                using var handle = Win32Kernel.CreateFileW(
                    extPath,
                    0,
                    Win32Kernel.FILE_SHARE_READ | Win32Kernel.FILE_SHARE_WRITE | Win32Kernel.FILE_SHARE_DELETE,
                    nint.Zero,
                    Win32Kernel.OPEN_EXISTING,
                    Win32Kernel.FILE_ATTRIBUTE_NORMAL,
                    nint.Zero);

                if (handle.IsInvalid || !Win32Kernel.GetFileSizeEx(handle, out long len))
                    return (0, 0);

                return (len, EstimateBytesForAlgorithm(extPath, len, attrs));
            }
            catch
            {
                return (0, 0);
            }
        }

        private long EstimateBytesForAlgorithm(string anyPath, long fileSize, uint attrs)
        {
            if (fileSize <= 0) return 0;
            if ((attrs & (Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_OPEN)) != 0)
                return 0;

            var vol = _wiper.GetVolumeInfo(anyPath);
            var alg = _wiper.ResolveEffectiveAlgorithm(_configuredAlgorithm, _settings, vol.MediaType);
            long wipeLen = fileSize < 1024 ? fileSize : AlignUp(fileSize, vol.ClusterSize);
            return wipeLen * alg.PassCount;
        }

        private void EnqueueWork(string path, bool isDirectory, long fileSize, long estimatedBytes)
        {
            _workQueue.Enqueue((path, isDirectory, fileSize));
            Interlocked.Increment(ref _totalItems);
            if (estimatedBytes > 0)
                Interlocked.Add(ref _totalBytesToWrite, estimatedBytes);
            _signal.Release();
        }

        public async Task<WipeResult> RunAsync()
        {
            // Determine concurrency: SSD/NVMe up to 4 concurrent files, HDD 1 (spec 8.5).
            // If directories are queued (post-order), run directory deletions after files in single-worker mode or keep simple order for directories!
            // Actually, if we process files concurrently and only delete directories when queue is drained or sequentially,
            // Wait: if we have subdirectories, parallel workers could try to delete a parent directory before a sibling worker finishes a file inside it!
            // Solution: keep files in _fileQueue (parallel up to 4 on SSD) and directories in a post-order list/stack, or run directories sequentially after files finish!
            // Let's separate _fileQueue and _dirQueue! Wait - what if user drops another folder while running?
            // Easy: run a worker loop per phase, or only dequeue a directory when all its child files are done (Wait: if we track active file count == 0 and _fileQueue.IsEmpty, drain _dirQueue!).
            // Let's implement that cleanly right here!
            return await ExecuteLoopAsync().ConfigureAwait(false);
        }

        private async Task<WipeResult> ExecuteLoopAsync()
        {
            // Separate directories so files can run in parallel without racing parent RemoveDirectory!
            var dirList = new ConcurrentQueue<string>();

            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(_ct);

            Task progressTask = Task.Run(async () =>
            {
                try
                {
                    while (await timer.WaitForNextTickAsync(timerCts.Token).ConfigureAwait(false))
                    {
                        ReportProgress();
                    }
                }
                catch (OperationCanceledException) { }
            }, CancellationToken.None);

            try
            {
                // Process batches until completedAdding and both queues are empty (or cancelled).
                while (!_ct.IsCancellationRequested)
                {
                    if (_workQueue.IsEmpty)
                    {
                        if (_completedAdding && TryClose()) break;
                        try
                        {
                            await _signal.WaitAsync(100, _ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) { break; }
                        continue;
                    }

                    // Drain current items: run files with adaptive concurrency (up to ConfiguredMax, <= 50% disk I/O),
                    // hold directories until files in batch finish.
                    var batchFiles = new List<(string Path, long FileSize)>();
                    while (_workQueue.TryDequeue(out var item))
                    {
                        if (item.IsDirectory)
                            dirList.Enqueue(item.Path);
                        else
                            batchFiles.Add((item.Path, item.FileSize));
                    }

                    if (batchFiles.Count > 0 && !_ct.IsCancellationRequested)
                    {
                        await Parallel.ForEachAsync(
                            batchFiles,
                            new ParallelOptions { MaxDegreeOfParallelism = _concurrency.ConfiguredMax, CancellationToken = CancellationToken.None },
                            async (fileItem, _) =>
                            {
                                if (_ct.IsCancellationRequested)
                                    return;

                                string driveRoot = GetDriveRoot(fileItem.Path);
                                var vol = _wiper.GetVolumeInfo(fileItem.Path);
                                if (!await _concurrency.AcquireSlotAsync(fileItem.FileSize, driveRoot, vol.MediaType, _ct).ConfigureAwait(false))
                                    return;

                                Interlocked.Increment(ref _activeWorkers);
                                try
                                {
                                    ProcessSingleFile(fileItem.Path);
                                }
                                finally
                                {
                                    Interlocked.Decrement(ref _activeWorkers);
                                    _concurrency.ReleaseSlot();
                                    Interlocked.Increment(ref _completedItems);
                                }
                            }).ConfigureAwait(false);
                    }

                    // Only delete directories if not cancelled and no more files are currently queued
                    if (!_ct.IsCancellationRequested)
                    {
                        while (dirList.TryDequeue(out string? dirPath))
                        {
                            if (_ct.IsCancellationRequested) break;
                            ProcessSingleDirectory(dirPath);
                            Interlocked.Increment(ref _completedItems);
                        }
                    }
                }
            }
            finally
            {
                timerCts.Cancel();
                try { await progressTask.ConfigureAwait(false); } catch { }
                ReportProgress();
                _stopwatch.Stop();
            }

            return new WipeResult(
                SucceededCount: (int)Interlocked.Read(ref _succeededCount),
                FailedCount: (int)Interlocked.Read(ref _failedCount),
                NoticeCount: (int)Interlocked.Read(ref _noticeCount),
                TotalBytesProcessed: Interlocked.Read(ref _bytesProcessed),
                Elapsed: _stopwatch.Elapsed,
                WasCancelled: _ct.IsCancellationRequested,
                Issues: _issues.ToArray());
        }

        private static string GetDriveRoot(string path)
        {
            try
            {
                string stripped = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
                return Path.GetPathRoot(Path.GetFullPath(stripped)) ?? "";
            }
            catch
            {
                return "";
            }
        }

        private void ProcessSingleFile(string rawPath)
        {
            string displayName = Path.GetFileName(rawPath);
            if (string.IsNullOrEmpty(displayName)) displayName = rawPath;
            Volatile.Write(ref _currentItemName, displayName);

            if (PathGuard.IsProtectedPath(rawPath, _appBaseDirOverride))
            {
                RecordIssue(rawPath, displayName, FailureReason.ProtectedPath);
                return;
            }

            string extPath = PathGuard.ToExtendedPath(rawPath);
            uint attrs = Win32Kernel.GetFileAttributesW(extPath);
            if (attrs == Win32Kernel.INVALID_FILE_ATTRIBUTES)
            {
                RecordIssue(rawPath, displayName, MapWin32Error(Marshal.GetLastWin32Error(), FailureReason.NotFound));
                return;
            }

            // Cloud placeholder (OneDrive online-only): delete without downloading (section 8.2)
            if ((attrs & (Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS | Win32Kernel.FILE_ATTRIBUTE_RECALL_ON_OPEN | Win32Kernel.FILE_ATTRIBUTE_OFFLINE)) != 0)
            {
                if (Win32Kernel.DeleteFileW(extPath))
                {
                    Interlocked.Increment(ref _succeededCount);
                    RecordIssue(rawPath, displayName, FailureReason.CloudPlaceholder);
                }
                else
                {
                    RecordIssue(rawPath, displayName, MapWin32Error(Marshal.GetLastWin32Error(), FailureReason.AccessDenied));
                }
                return;
            }

            // Symbolic link / reparse point: delete only the link itself (FR-16, 8.2)
            if ((attrs & Win32Kernel.FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            {
                bool deleted = (attrs & Win32Kernel.FILE_ATTRIBUTE_DIRECTORY) != 0
                    ? Win32Kernel.RemoveDirectoryW(extPath)
                    : Win32Kernel.DeleteFileW(extPath);

                if (deleted)
                    Interlocked.Increment(ref _succeededCount);
                else
                    RecordIssue(rawPath, displayName, MapWin32Error(Marshal.GetLastWin32Error(), FailureReason.AccessDenied));
                return;
            }

            // Clear ReadOnly attribute (8.1 step 2)
            if ((attrs & Win32Kernel.FILE_ATTRIBUTE_READONLY) != 0)
            {
                Win32Kernel.SetFileAttributesW(extPath, attrs & ~Win32Kernel.FILE_ATTRIBUTE_READONLY);
            }

            var vol = _wiper.GetVolumeInfo(rawPath);
            bool isNotGuaranteed =
                (attrs & (Win32Kernel.FILE_ATTRIBUTE_COMPRESSED | Win32Kernel.FILE_ATTRIBUTE_SPARSE_FILE | Win32Kernel.FILE_ATTRIBUTE_ENCRYPTED)) != 0 ||
                PathGuard.IsNetworkPath(rawPath) ||
                string.Equals(vol.FileSystem, "ReFS", StringComparison.OrdinalIgnoreCase);

            // Enumerate ADS before exclusive open if enabled
            IReadOnlyList<AlternateStreamInfo> adsList = _settings.WipeAlternateDataStreams
                ? StreamEnumerator.GetAlternateDataStreams(extPath)
                : [];

            // Exclusive open (8.1 step 3)
            SafeFileHandle handle = Win32Kernel.CreateFileW(
                extPath,
                Win32Kernel.GENERIC_READ | Win32Kernel.GENERIC_WRITE,
                Win32Kernel.FILE_SHARE_NONE,
                nint.Zero,
                Win32Kernel.OPEN_EXISTING,
                Win32Kernel.FILE_FLAG_SEQUENTIAL_SCAN,
                nint.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                RestoreReadOnly(extPath, attrs);
                RecordIssue(rawPath, displayName, MapWin32Error(err, FailureReason.AccessDenied));
                return;
            }

            bool closed = false;
            try
            {
                // Hard link check (8.2)
                if (Win32Kernel.GetFileInformationByHandle(handle, out var info) && info.nNumberOfLinks > 1)
                {
                    handle.Dispose();
                    closed = true;
                    RestoreReadOnly(extPath, attrs);
                    RecordIssue(rawPath, displayName, FailureReason.HardLink);
                    return;
                }

                if (!Win32Kernel.GetFileSizeEx(handle, out long fileSize))
                {
                    RecordIssue(rawPath, displayName, FailureReason.DiskError);
                    return;
                }

                WipeAlgorithm effectiveAlg = _wiper.ResolveEffectiveAlgorithm(_configuredAlgorithm, _settings, vol.MediaType);
                _totalPasses = effectiveAlg.PassCount;

                if (fileSize > 0)
                {
                    long wipeLength = fileSize < 1024
                        ? fileSize
                        : AlignUp(fileSize, vol.ClusterSize);

                    for (int passIdx = 0; passIdx < effectiveAlg.Passes.Count; passIdx++)
                    {
                        if (_ct.IsCancellationRequested)
                            break; // Section 10.3: finish truncating & deleting even if stopped!

                        _currentPass = passIdx + 1;
                        PassSpec pass = effectiveAlg.Passes[passIdx];

                        using IPatternSource pattern = pass.CreatePatternSource();
                        string driveRoot = GetDriveRoot(rawPath);
                        VerifyMode verifyMode = _ct.IsCancellationRequested ? VerifyMode.None : pass.VerifyMode;
                        if (!OverwriteStream(handle, wipeLength, pattern, driveRoot, verifyMode, out FailureReason failReason))
                        {
                            RecordIssue(rawPath, displayName, failReason);
                            return;
                        }
                    }

                    // Truncate to 0 and flush (8.1 step 8)
                    if (!Win32Kernel.SetFilePointerEx(handle, 0, out _, Win32Kernel.FILE_BEGIN) ||
                        !Win32Kernel.SetEndOfFile(handle) ||
                        !Win32Kernel.FlushFileBuffers(handle))
                    {
                        RecordIssue(rawPath, displayName, FailureReason.DiskError);
                        return;
                    }
                }

                // Scrub timestamps (8.1 step 9)
                if (_settings.WipeNamesAndTimestamps)
                {
                    var ft = Win32Kernel.FILETIME.FromDateTimeUtc(ScrubTimestampUtc);
                    Win32Kernel.SetFileTime(handle, in ft, in ft, in ft);
                }

                handle.Dispose();
                closed = true;

                // Wipe Alternate Data Streams (8.1 step 7)
                if (adsList.Count > 0 && !_ct.IsCancellationRequested)
                {
                    WipeAlternateStreams(extPath, adsList, effectiveAlg);
                }

                // Random rename and delete (8.1 steps 10-11)
                string pathToDelete = extPath;
                if (_settings.WipeNamesAndTimestamps)
                {
                    pathToDelete = TryRandomRename(extPath, isDirectory: false);
                }

                if (!Win32Kernel.DeleteFileW(pathToDelete))
                {
                    RecordIssue(rawPath, displayName, MapWin32Error(Marshal.GetLastWin32Error(), FailureReason.AccessDenied));
                    return;
                }

                Interlocked.Increment(ref _succeededCount);
                if (isNotGuaranteed)
                {
                    RecordIssue(rawPath, displayName, FailureReason.NotGuaranteed);
                }
            }
            finally
            {
                if (!closed)
                    handle.Dispose();
            }
        }

        // The file is being left in place, so undo the ReadOnly change made in step 2.
        private static void RestoreReadOnly(string extPath, uint attrs)
        {
            if ((attrs & Win32Kernel.FILE_ATTRIBUTE_READONLY) != 0)
                Win32Kernel.SetFileAttributesW(extPath, attrs);
        }

        private void ProcessSingleDirectory(string rawPath)
        {
            string displayName = Path.GetFileName(rawPath.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(displayName)) displayName = rawPath;
            Volatile.Write(ref _currentItemName, displayName);

            if (PathGuard.IsProtectedPath(rawPath, _appBaseDirOverride))
            {
                RecordIssue(rawPath, displayName, FailureReason.ProtectedPath);
                return;
            }

            string extPath = PathGuard.ToExtendedPath(rawPath);
            uint attrs = Win32Kernel.GetFileAttributesW(extPath);
            if (attrs == Win32Kernel.INVALID_FILE_ATTRIBUTES)
                return; // Already gone

            bool isReparse = (attrs & Win32Kernel.FILE_ATTRIBUTE_REPARSE_POINT) != 0;

            // A folder that still holds a failed or skipped child stays: keep its name and timestamps.
            if (!isReparse && !IsDirectoryEmpty(extPath))
                return; // The child already reported why

            if ((attrs & Win32Kernel.FILE_ATTRIBUTE_READONLY) != 0)
            {
                Win32Kernel.SetFileAttributesW(extPath, attrs & ~Win32Kernel.FILE_ATTRIBUTE_READONLY);
            }

            if (!isReparse && _settings.WipeNamesAndTimestamps)
            {
                using var dirHandle = Win32Kernel.CreateFileW(
                    extPath,
                    Win32Kernel.GENERIC_WRITE,
                    Win32Kernel.FILE_SHARE_READ | Win32Kernel.FILE_SHARE_WRITE | Win32Kernel.FILE_SHARE_DELETE,
                    nint.Zero,
                    Win32Kernel.OPEN_EXISTING,
                    Win32Kernel.FILE_FLAG_BACKUP_SEMANTICS,
                    nint.Zero);

                if (!dirHandle.IsInvalid)
                {
                    var ft = Win32Kernel.FILETIME.FromDateTimeUtc(ScrubTimestampUtc);
                    Win32Kernel.SetFileTime(dirHandle, in ft, in ft, in ft);
                }

                extPath = TryRandomRename(extPath, isDirectory: true);
            }

            if (Win32Kernel.RemoveDirectoryW(extPath))
            {
                Interlocked.Increment(ref _succeededCount);
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                // If directory wasn't empty because a child failed or was skipped (e.g., InUse/HardLink),
                // don't double-report if child already reported, unless standalone failure.
                if (err != 145) // ERROR_DIR_NOT_EMPTY
                {
                    RecordIssue(rawPath, displayName, MapWin32Error(err, FailureReason.AccessDenied));
                }
            }
        }

        private static bool IsDirectoryEmpty(string extPath)
        {
            nint findHandle = Win32Kernel.FindFirstFileW(extPath.TrimEnd('\\') + "\\*", out var findData);
            if (findHandle == InvalidFindHandle || findHandle == nint.Zero)
                return true; // Let RemoveDirectoryW decide

            try
            {
                do
                {
                    if (GetFileName(in findData) is not ("." or ".."))
                        return false;
                }
                while (Win32Kernel.FindNextFileW(findHandle, out findData));
                return true;
            }
            finally
            {
                Win32Kernel.FindClose(findHandle);
            }
        }

        private unsafe bool OverwriteStream(
            SafeFileHandle handle,
            long length,
            IPatternSource pattern,
            string driveRoot,
            VerifyMode verifyMode,
            out FailureReason failureReason)
        {
            failureReason = FailureReason.None;
            if (!Win32Kernel.SetFilePointerEx(handle, 0, out _, Win32Kernel.FILE_BEGIN))
            {
                failureReason = FailureReason.DiskError;
                return false;
            }

            int bufSize = (int)Math.Min(DefaultBufferSize, Math.Max(4096, length));
            byte* writeBuf = (byte*)NativeMemory.AlignedAlloc((nuint)bufSize, 4096);
            try
            {
                long offset = 0;
                while (offset < length)
                {
                    if (_ct.IsCancellationRequested)
                        return true; // Caller will truncate and delete

                    int chunk = (int)Math.Min(bufSize, length - offset);
                    pattern.Fill(new Span<byte>(writeBuf, chunk), offset);

                    int writtenTotal = 0;
                    while (writtenTotal < chunk)
                    {
                        if (!Win32Kernel.WriteFile(handle, writeBuf + writtenTotal, (uint)(chunk - writtenTotal), out uint written, nint.Zero) || written == 0)
                        {
                            failureReason = FailureReason.DiskError;
                            return false;
                        }
                        writtenTotal += (int)written;
                    }

                    offset += chunk;
                    Interlocked.Add(ref _bytesProcessed, chunk);

                    if (offset < length && !_ct.IsCancellationRequested)
                    {
                        int delayMs = _concurrency.GetWriteChunkDelayMs(driveRoot);
                        if (delayMs > 0)
                            Thread.Sleep(delayMs);
                    }
                }

                if (!Win32Kernel.FlushFileBuffers(handle))
                {
                    failureReason = FailureReason.DiskError;
                    return false;
                }

                if (verifyMode != VerifyMode.None)
                {
                    byte* expectedBuf = (byte*)NativeMemory.AlignedAlloc((nuint)bufSize, 4096);
                    try
                    {
                        if (verifyMode == VerifyMode.Full)
                        {
                            if (!Win32Kernel.SetFilePointerEx(handle, 0, out _, Win32Kernel.FILE_BEGIN))
                            {
                                failureReason = FailureReason.VerificationFailed;
                                return false;
                            }

                            long readOffset = 0;
                            while (readOffset < length)
                            {
                                int chunk = (int)Math.Min(bufSize, length - readOffset);
                                if (!VerifyRange(handle, writeBuf, expectedBuf, pattern, readOffset, chunk))
                                {
                                    failureReason = FailureReason.VerificationFailed;
                                    return false;
                                }
                                readOffset += chunk;
                            }
                        }
                        else if (verifyMode == VerifyMode.Sample)
                        {
                            var ranges = SampleVerificationHelper.GetSampleRanges(length);
                            foreach (var (sampleOffset, sampleLen) in ranges)
                            {
                                if (!VerifyRange(handle, writeBuf, expectedBuf, pattern, sampleOffset, sampleLen))
                                {
                                    failureReason = FailureReason.VerificationFailed;
                                    return false;
                                }
                            }
                        }
                    }
                    finally
                    {
                        NativeMemory.AlignedFree(expectedBuf);
                    }
                }

                return true;
            }
            finally
            {
                NativeMemory.AlignedFree(writeBuf);
            }
        }

        private static unsafe bool VerifyRange(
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
                if (!Win32Kernel.ReadFile(handle, readBuf + readTotal, (uint)(length - readTotal), out uint bytesRead, nint.Zero) || bytesRead == 0)
                    return false;
                readTotal += (int)bytesRead;
            }

            var expectedSpan = new Span<byte>(expectedBuf, length);
            pattern.Fill(expectedSpan, offset);
            return new ReadOnlySpan<byte>(readBuf, length).SequenceEqual(expectedSpan);
        }

        private unsafe void WipeAlternateStreams(string extFilePath, IReadOnlyList<AlternateStreamInfo> streams, WipeAlgorithm alg)
        {
            PassSpec pass = alg.Passes[0];
            using IPatternSource pattern = pass.CreatePatternSource();

            foreach (var ads in streams)
            {
                string streamPath = extFilePath + ads.StreamName;
                using var handle = Win32Kernel.CreateFileW(
                    streamPath,
                    Win32Kernel.GENERIC_READ | Win32Kernel.GENERIC_WRITE,
                    Win32Kernel.FILE_SHARE_NONE,
                    nint.Zero,
                    Win32Kernel.OPEN_EXISTING,
                    Win32Kernel.FILE_FLAG_SEQUENTIAL_SCAN,
                    nint.Zero);

                if (!handle.IsInvalid && ads.Size > 0)
                {
                    int bufSize = (int)Math.Min(DefaultBufferSize, Math.Max(4096, ads.Size));
                    byte* buf = (byte*)NativeMemory.AlignedAlloc((nuint)bufSize, 4096);
                    try
                    {
                        long offset = 0;
                        while (offset < ads.Size)
                        {
                            int chunk = (int)Math.Min(bufSize, ads.Size - offset);
                            pattern.Fill(new Span<byte>(buf, chunk), offset);
                            Win32Kernel.WriteFile(handle, buf, (uint)chunk, out _, nint.Zero);
                            offset += chunk;
                        }
                        Win32Kernel.FlushFileBuffers(handle);
                        Win32Kernel.SetFilePointerEx(handle, 0, out _, Win32Kernel.FILE_BEGIN);
                        Win32Kernel.SetEndOfFile(handle);
                    }
                    finally
                    {
                        NativeMemory.AlignedFree(buf);
                    }
                }

                Win32Kernel.DeleteFileW(streamPath);
            }
        }

        private static string TryRandomRename(string extPath, bool isDirectory)
        {
            string? dir = Path.GetDirectoryName(extPath);
            string name = Path.GetFileName(extPath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name))
                return extPath;

            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            int len = Math.Max(4, name.Length);
            char[] heapChars = len <= 260 ? [] : new char[len];
            Span<char> stackChars = stackalloc char[260];

            for (int attempt = 0; attempt < 8; attempt++)
            {
                Span<char> chars = len <= 260 ? stackChars[..len] : heapChars;
                for (int i = 0; i < len; i++)
                {
                    chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
                }

                string candidate = Path.Combine(dir, new string(chars));
                if (Win32Kernel.MoveFileW(extPath, candidate))
                    return candidate;
            }

            return extPath;
        }

        private void RecordIssue(string path, string displayName, FailureReason reason)
        {
            bool isHard = FailureReasonMessages.IsHardFailure(reason);
            if (isHard)
                Interlocked.Increment(ref _failedCount);
            else
                Interlocked.Increment(ref _noticeCount);

            _issues.Add(new WipeItemIssue(
                TargetPath: path,
                DisplayName: displayName,
                Reason: reason,
                Message: FailureReasonMessages.ToUserMessage(reason),
                IsHardFailure: isHard));
        }

        private void ReportProgress()
        {
            if (_progress is null) return;
            long bytes = Interlocked.Read(ref _bytesProcessed);
            long totalBytes = Interlocked.Read(ref _totalBytesToWrite);
            int done = (int)Interlocked.Read(ref _completedItems);
            int total = (int)Interlocked.Read(ref _totalItems);

            var (bps, eta) = _speedTracker.Update(_stopwatch.ElapsedMilliseconds, bytes, totalBytes);
            _progress.Report(new WipeProgress(
                Mode: WipeMode.File,
                CompletedItems: Math.Min(done, total),
                TotalItems: total,
                BytesProcessed: bytes,
                TotalBytes: totalBytes,
                BytesPerSecond: bps,
                EstimatedRemaining: eta,
                CurrentItemName: Volatile.Read(ref _currentItemName),
                CurrentPass: _currentPass,
                TotalPasses: _totalPasses));
        }

        private static FailureReason MapWin32Error(int err, FailureReason fallback) => err switch
        {
            Win32Kernel.ERROR_SHARING_VIOLATION or Win32Kernel.ERROR_LOCK_VIOLATION => FailureReason.InUse,
            Win32Kernel.ERROR_ACCESS_DENIED => FailureReason.AccessDenied,
            Win32Kernel.ERROR_FILE_NOT_FOUND or Win32Kernel.ERROR_PATH_NOT_FOUND => FailureReason.NotFound,
            Win32Kernel.ERROR_DISK_FULL or Win32Kernel.ERROR_HANDLE_DISK_FULL => FailureReason.DiskError,
            _ => fallback
        };

        private static unsafe string GetFileName(in Win32Kernel.WIN32_FIND_DATAW data)
        {
            fixed (char* p = data.cFileName)
            {
                return new string(p);
            }
        }
    }

    public Session CreateSession(
        WipeAlgorithm algorithm,
        AppSettings settings,
        IProgress<WipeProgress>? progress = null,
        CancellationToken ct = default,
        string? appBaseDirOverride = null,
        IDiskIoProbe? ioProbe = null)
    {
        return new Session(this, algorithm, settings, progress, ct, appBaseDirOverride, ioProbe);
    }

    public Task<WipeResult> WipeAsync(
        IEnumerable<string> paths,
        WipeAlgorithm algorithm,
        AppSettings settings,
        IProgress<WipeProgress>? progress = null,
        CancellationToken ct = default,
        string? appBaseDirOverride = null,
        IDiskIoProbe? ioProbe = null)
    {
        var session = CreateSession(algorithm, settings, progress, ct, appBaseDirOverride, ioProbe);
        session.EnqueuePaths(paths);
        session.CompleteAdding();
        return session.RunAsync();
    }

    internal WipeAlgorithm ResolveEffectiveAlgorithm(WipeAlgorithm configured, AppSettings settings, DriveMediaType mediaType)
    {
        if (settings.LimitSsdToSinglePass && mediaType == DriveMediaType.Ssd && configured.PassCount > 1)
            return AlgorithmCatalog.Random1;
        return configured;
    }

    internal unsafe (DriveMediaType MediaType, uint ClusterSize, string FileSystem) GetVolumeInfo(string anyPath)
    {
        string? root;
        try
        {
            string stripped = anyPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? anyPath[4..] : anyPath;
            root = Path.GetPathRoot(Path.GetFullPath(stripped));
        }
        catch
        {
            return (DriveMediaType.Unknown, 4096, "");
        }

        if (string.IsNullOrEmpty(root))
            return (DriveMediaType.Unknown, 4096, "");

        return _volumeCache.GetOrAdd(root, static r =>
        {
            uint clusterSize = 4096;
            if (Win32Kernel.GetDiskFreeSpaceW(r, out uint spc, out uint bps, out _, out _) && spc > 0 && bps > 0)
            {
                clusterSize = spc * bps;
            }

            string fs = "";
            char* fsBuf = stackalloc char[64];
            if (Win32Kernel.GetVolumeInformationW(r, null, 0, out _, out _, out _, fsBuf, 64))
            {
                fs = new string(fsBuf);
            }

            DriveType dt = DriveType.Fixed;
            try { dt = new DriveInfo(r).DriveType; } catch { }
            DriveMediaType media = MediaTypeProbe.Probe(r, dt);
            return (media, clusterSize, fs);
        });
    }

    private static long AlignUp(long size, uint clusterSize)
    {
        if (clusterSize <= 1) return size;
        long rem = size % clusterSize;
        return rem == 0 ? size : size + (clusterSize - rem);
    }
}
