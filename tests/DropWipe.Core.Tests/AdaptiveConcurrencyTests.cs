using System.Windows.Forms;
using DropWipe.App.Views;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Drives;
using DropWipe.Core.Files;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;
using Xunit;

namespace DropWipe.Core.Tests;

[Collection("Localization")]
public class AdaptiveConcurrencyTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppLanguage _origLang;

    public AdaptiveConcurrencyTests()
    {
        _origLang = AppLocalizer.Preference;
        AppLocalizer.SetLanguage(AppLanguage.Korean);
        _tempDir = Path.Combine(Path.GetTempPath(), "DropWipeConcTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        AppLocalizer.SetLanguage(_origLang);
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    private sealed class FakeDiskIoProbe : IDiskIoProbe
    {
        private long _idle;
        private long _query;
        public double ActivePercentToSimulate { get; set; } = 10.0;

        public bool TrySample(string driveRoot, out DiskIoSample sample)
        {
            const long step = 2_000_000; // 200 ms in 100-ns units
            _query += step;
            long activeTicks = (long)(step * (ActivePercentToSimulate / 100.0));
            _idle += (step - activeTicks);
            sample = new DiskIoSample(_idle, _query);
            return true;
        }
    }

    [Fact]
    public void ConfiguredMax_ClampsBetween1And32()
    {
        Assert.Equal(1, new AdaptiveConcurrencyController(0).ConfiguredMax);
        Assert.Equal(32, new AdaptiveConcurrencyController(64).ConfiguredMax);
        Assert.Equal(16, new AdaptiveConcurrencyController(16).ConfiguredMax);

        var settings = new AppSettings { MaxConcurrentFiles = 100 };
        settings.Normalize();
        Assert.Equal(32, settings.MaxConcurrentFiles);

        settings.MaxConcurrentFiles = -5;
        settings.Normalize();
        Assert.Equal(1, settings.MaxConcurrentFiles);
    }

    [Fact]
    public void ComputeSizeBasedCap_ScalesByFileSizeAndMediaType()
    {
        var ctrl = new AdaptiveConcurrencyController(32);

        int tinySsd = ctrl.ComputeSizeBasedCap(4 * 1024, DriveMediaType.Ssd);
        int mediumSsd = ctrl.ComputeSizeBasedCap(1024 * 1024, DriveMediaType.Ssd);
        int largeSsd = ctrl.ComputeSizeBasedCap(32 * 1024 * 1024, DriveMediaType.Ssd);
        int hugeSsd = ctrl.ComputeSizeBasedCap(256L * 1024 * 1024, DriveMediaType.Ssd);

        Assert.Equal(32, tinySsd);
        Assert.True(mediumSsd < tinySsd && mediumSsd >= 2);
        Assert.True(largeSsd <= 4);
        Assert.True(hugeSsd <= 2);

        Assert.Equal(1, ctrl.ComputeSizeBasedCap(1024 * 1024, DriveMediaType.Hdd));
    }

    [Fact]
    public void DiskIoThrottling_ReducesConcurrencyAndPacesWritesAbove50Percent()
    {
        var fakeProbe = new FakeDiskIoProbe { ActivePercentToSimulate = 15.0 };
        var ctrl = new AdaptiveConcurrencyController(32, fakeProbe);

        // Baseline sample + low I/O
        Assert.Equal(32, ctrl.GetEffectiveLimit(4 * 1024, @"C:\", DriveMediaType.Ssd));
        Assert.Equal(0, ctrl.GetWriteChunkDelayMs(@"C:\"));

        // Force probe sample interval expiration by simulating > 50% I/O over multiple updates
        fakeProbe.ActivePercentToSimulate = 80.0;
        // Wait > 150ms for rate-limited sampler
        Thread.Sleep(170);
        int throttledLimit = ctrl.GetEffectiveLimit(4 * 1024, @"C:\", DriveMediaType.Ssd);
        int chunkDelay = ctrl.GetWriteChunkDelayMs(@"C:\");

        Assert.True(throttledLimit < 32, $"Expected limit < 32 when I/O > 50%, got {throttledLimit}");
        Assert.True(chunkDelay > 0, $"Expected pacing delay > 0 when I/O > 50%, got {chunkDelay}");
    }

    [Fact]
    public void KernelDiskIoProbe_SamplesSystemDriveWithoutElevation()
    {
        var probe = new KernelDiskIoProbe();
        string sysRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        bool ok1 = probe.TrySample(sysRoot, out var s1);
        Thread.Sleep(30);
        bool ok2 = probe.TrySample(sysRoot, out var s2);

        Assert.True(ok1);
        Assert.True(ok2);
        Assert.True(s2.QueryTime100Ns > s1.QueryTime100Ns);
    }

    [Fact]
    public async Task FileWiper_ProcessesBatchWithHighConfiguredConcurrency()
    {
        var files = new List<string>();
        for (int i = 0; i < 20; i++)
        {
            string p = Path.Combine(_tempDir, $"batch_{i}.txt");
            File.WriteAllText(p, $"payload_{i}");
            files.Add(p);
        }

        var wiper = new FileWiper();
        var settings = new AppSettings { MaxConcurrentFiles = 16, LimitSsdToSinglePass = false };
        var res = await wiper.WipeAsync(files, AlgorithmCatalog.Random1, settings);

        Assert.Equal(20, res.SucceededCount);
        Assert.Equal(0, res.FailedCount);
        Assert.Empty(Directory.GetFiles(_tempDir));
    }

    [Fact]
    public void SettingsView_MaxConcurrentFilesControl_UpdatesAndClamps1To32()
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                var store = new SettingsStore(_tempDir);
                var settings = new AppSettings { MaxConcurrentFiles = 8 };
                using var view = new SettingsView(settings, store) { Size = new System.Drawing.Size(308, 400) };

                var num = FindNumeric(view, "동시 처리 파일 수 (최대 32)");
                Assert.NotNull(num);
                Assert.Equal(1m, num!.Minimum);
                Assert.Equal(32m, num.Maximum);
                Assert.Equal(8m, num.Value);

                num.Value = 24m;
                Assert.Equal(24, settings.MaxConcurrentFiles);
                Assert.Equal(24, store.Load().MaxConcurrentFiles);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(captured).Throw();
    }

    private static NumericUpDown? FindNumeric(Control root, string accessibleName)
    {
        foreach (Control c in root.Controls)
        {
            if (c is NumericUpDown nud && nud.AccessibleName == accessibleName)
                return nud;
            var nested = FindNumeric(c, accessibleName);
            if (nested is not null)
                return nested;
        }
        return null;
    }
}

