using DropWipe.Core.Drives;
using DropWipe.Core.Jobs;
using DropWipe.Core.Settings;
using Xunit;

namespace DropWipe.Core.Tests;

public class SettingsAndDriveTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsAndDriveTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "DropWipeSettingsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void SettingsStore_SaveAndLoad_RoundTripsAndClampsValues()
    {
        var store = new SettingsStore(_tempDir);
        var s = new AppSettings
        {
            LastMode = WipeMode.Drive,
            FileAlgorithmId = "dod3",
            DriveAlgorithmId = "rand1v",
            ShowLegacyAlgorithms = true,
            LimitSsdToSinglePass = false,
            SystemDriveReserveGb = 99, // should clamp to 10
            Theme = ThemePreference.Dark,
            AlwaysOnTop = true,
            EnableLog = true,
            WindowX = 420,
            WindowY = 180
        };

        store.Save(s);
        var loaded = store.Load();

        Assert.Equal(WipeMode.Drive, loaded.LastMode);
        Assert.Equal("dod3", loaded.FileAlgorithmId);
        Assert.Equal("rand1v", loaded.DriveAlgorithmId);
        Assert.True(loaded.ShowLegacyAlgorithms);
        Assert.False(loaded.LimitSsdToSinglePass);
        Assert.Equal(10, loaded.SystemDriveReserveGb);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.True(loaded.AlwaysOnTop);
        Assert.True(loaded.EnableLog);
        Assert.Equal(420, loaded.WindowX);
        Assert.Equal(180, loaded.WindowY);
    }

    [Fact]
    public void SettingsStore_AppendOperationLog_DoesNotLeakFileNames()
    {
        var store = new SettingsStore(_tempDir);
        var res = new WipeResult(
            SucceededCount: 3,
            FailedCount: 1,
            NoticeCount: 0,
            TotalBytesProcessed: 4096,
            Elapsed: TimeSpan.FromSeconds(2.5),
            WasCancelled: false,
            Issues:
            [
                new WipeItemIssue(@"C:\Users\Alice\top_secret_payroll.xlsx", "top_secret_payroll.xlsx", FailureReason.InUse, "사용 중", true)
            ]);

        store.AppendOperationLog(WipeMode.File, "rand1", res);
        string logContent = File.ReadAllText(store.LogFilePath);

        Assert.DoesNotContain("top_secret_payroll", logContent);
        Assert.Contains("Mode=File", logContent);
        Assert.Contains("Alg=rand1", logContent);
        Assert.Contains("InUse:1", logContent);
    }

    [Fact]
    public void DriveCatalog_GetEligibleDrives_FindsAtLeastSystemDrive()
    {
        var drives = DriveCatalog.GetEligibleDrives();
        Assert.NotEmpty(drives);
        Assert.Contains(drives, d => d.IsSystemDrive);
    }

    [Fact]
    public void SpeedTracker_ComputesThroughputAndEta()
    {
        var tracker = new SpeedTracker(3000);
        tracker.Update(0, 0, 10_000_000);
        var (bps, eta) = tracker.Update(2000, 4_000_000, 10_000_000); // 4 MB in 2 sec = 2 MB/s

        Assert.InRange(bps, 1_900_000, 2_100_000);
        Assert.NotNull(eta);
        Assert.InRange(eta!.Value.TotalSeconds, 2.5, 3.5);
    }
}

