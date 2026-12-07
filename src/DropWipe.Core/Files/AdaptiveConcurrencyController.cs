using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DropWipe.Core.Drives;
using DropWipe.Core.Interop;
using Microsoft.Win32.SafeHandles;

namespace DropWipe.Core.Files;

public readonly record struct DiskIoSample(long IdleTime100Ns, long QueryTime100Ns);

public interface IDiskIoProbe
{
    bool TrySample(string driveRoot, out DiskIoSample sample);
}

public sealed class KernelDiskIoProbe : IDiskIoProbe
{
    public unsafe bool TrySample(string driveRoot, out DiskIoSample sample)
    {
        sample = default;
        if (string.IsNullOrWhiteSpace(driveRoot)) return false;

        char letter = char.ToUpperInvariant(driveRoot[0]);
        if (letter is < 'A' or > 'Z') return false;

        string volumePath = $@"\\.\{letter}:";
        using SafeFileHandle handle = Win32Kernel.CreateFileW(
            volumePath,
            0,
            Win32Kernel.FILE_SHARE_READ | Win32Kernel.FILE_SHARE_WRITE,
            nint.Zero,
            Win32Kernel.OPEN_EXISTING,
            0,
            nint.Zero);

        if (handle.IsInvalid) return false;

        Win32Kernel.DISK_PERFORMANCE perf = default;
        bool ok = Win32Kernel.DeviceIoControl(
            handle,
            Win32Kernel.IOCTL_DISK_PERFORMANCE,
            nint.Zero,
            0,
            (nint)(&perf),
            (uint)sizeof(Win32Kernel.DISK_PERFORMANCE),
            out uint returned,
            nint.Zero);

        if (!ok || returned < 72) return false;

        sample = new DiskIoSample(perf.IdleTime, perf.QueryTime);
        return true;
    }
}

/// <summary>
/// Dynamically adjusts concurrent file wiping (1..32) based on file size, media type,
/// and live Windows disk I/O utilization kept at or below 50%.
/// </summary>
public sealed class AdaptiveConcurrencyController
{
    public const int MinAllowedFiles = 1;
    public const int MaxAllowedFiles = 32;
    public const double MaxDiskIoPercent = 50.0;
    private const double RampUpThresholdPercent = 40.0;

    private sealed class DriveIoState
    {
        public bool HasBaseline;
        public DiskIoSample LastSample;
        public long LastSampleTickMs;
        public double SmoothedActivePercent;
        public double ThrottleFactor = 1.0;
    }

    private readonly IDiskIoProbe _probe;
    private readonly int _configuredMax;
    private readonly ConcurrentDictionary<string, DriveIoState> _driveStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _slotLock = new();
    private readonly SemaphoreSlim _slotWake = new(0);
    private int _activeCount;

    public AdaptiveConcurrencyController(int configuredMax, IDiskIoProbe? probe = null)
    {
        _configuredMax = Math.Clamp(configuredMax, MinAllowedFiles, MaxAllowedFiles);
        _probe = probe ?? new KernelDiskIoProbe();
    }

    public int ConfiguredMax => _configuredMax;

    public int ActiveCount => Volatile.Read(ref _activeCount);

    public int ComputeSizeBasedCap(long fileSize, DriveMediaType mediaType)
    {
        if (mediaType == DriveMediaType.Hdd)
        {
            return fileSize <= 64 * 1024 ? Math.Min(_configuredMax, 2) : 1;
        }

        return fileSize switch
        {
            <= 64 * 1024 => _configuredMax,                  // Tiny files: up to user max (<= 32)
            <= 4 * 1024 * 1024 => Math.Min(_configuredMax, Math.Max(2, (_configuredMax + 1) / 2)),
            <= 64 * 1024 * 1024 => Math.Min(_configuredMax, 4),
            _ => Math.Min(_configuredMax, 2)                 // Very large files: avoid I/O thrashing
        };
    }

    public double UpdateAndGetDiskIoPercent(string driveRoot)
    {
        if (string.IsNullOrWhiteSpace(driveRoot)) return 0;

        var state = _driveStates.GetOrAdd(driveRoot, _ => new DriveIoState());
        long nowMs = Environment.TickCount64;

        lock (state)
        {
            if (state.HasBaseline && nowMs - state.LastSampleTickMs < 150)
                return state.SmoothedActivePercent;

            if (!_probe.TrySample(driveRoot, out var current))
                return state.SmoothedActivePercent;

            if (!state.HasBaseline)
            {
                state.LastSample = current;
                state.LastSampleTickMs = nowMs;
                state.HasBaseline = true;
                return 0;
            }

            long dQuery = current.QueryTime100Ns - state.LastSample.QueryTime100Ns;
            long dIdle = current.IdleTime100Ns - state.LastSample.IdleTime100Ns;
            state.LastSample = current;
            state.LastSampleTickMs = nowMs;

            if (dQuery <= 0)
                return state.SmoothedActivePercent;

            double instant = Math.Clamp((1.0 - (double)dIdle / dQuery) * 100.0, 0.0, 100.0);
            state.SmoothedActivePercent = state.SmoothedActivePercent <= 0.01
                ? instant
                : (0.65 * instant + 0.35 * state.SmoothedActivePercent);

            if (state.SmoothedActivePercent > MaxDiskIoPercent)
            {
                double factor = state.SmoothedActivePercent > 70.0 ? 0.5 : 0.7;
                state.ThrottleFactor = Math.Max(0.1, state.ThrottleFactor * factor);
            }
            else if (state.SmoothedActivePercent < RampUpThresholdPercent)
            {
                state.ThrottleFactor = Math.Min(1.0, state.ThrottleFactor + 0.2);
            }

            return state.SmoothedActivePercent;
        }
    }

    public int GetEffectiveLimit(long fileSize, string driveRoot, DriveMediaType mediaType)
    {
        int sizeCap = ComputeSizeBasedCap(fileSize, mediaType);
        double ioPct = UpdateAndGetDiskIoPercent(driveRoot);

        double throttle = 1.0;
        if (!string.IsNullOrWhiteSpace(driveRoot) && _driveStates.TryGetValue(driveRoot, out var state))
        {
            lock (state)
            {
                throttle = state.ThrottleFactor;
            }
        }

        int effective = Math.Max(1, (int)Math.Floor(sizeCap * throttle));
        if (ioPct > MaxDiskIoPercent && sizeCap > 1)
        {
            effective = Math.Min(effective, Math.Max(1, sizeCap / 2));
        }

        return Math.Clamp(effective, 1, _configuredMax);
    }

    /// <summary>
    /// Returns an optional pacing delay (ms) between sequential write chunks when disk I/O exceeds 50%.
    /// </summary>
    public int GetWriteChunkDelayMs(string driveRoot)
    {
        double ioPct = UpdateAndGetDiskIoPercent(driveRoot);
        if (ioPct <= MaxDiskIoPercent) return 0;

        // Proportional backoff (10..50 ms) so active disk I/O stays under 50%.
        double excess = ioPct - MaxDiskIoPercent;
        return Math.Clamp((int)Math.Round(10 + excess * 0.8), 10, 50);
    }

    public async Task<bool> AcquireSlotAsync(long fileSize, string driveRoot, DriveMediaType mediaType, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            int limit = GetEffectiveLimit(fileSize, driveRoot, mediaType);
            lock (_slotLock)
            {
                if (_activeCount < limit || _activeCount == 0)
                {
                    _activeCount++;
                    return true;
                }
            }

            try
            {
                await _slotWake.WaitAsync(50, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        return false;
    }

    public void ReleaseSlot()
    {
        lock (_slotLock)
        {
            if (_activeCount > 0)
                _activeCount--;
        }
        _slotWake.Release();
    }
}
