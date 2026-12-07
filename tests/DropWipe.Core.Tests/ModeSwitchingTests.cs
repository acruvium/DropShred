using System.Windows.Forms;
using DropWipe.App;
using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.App.Views;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;
using Xunit;
using CaptionButton = DropWipe.App.Controls.CaptionButton;

namespace DropWipe.Core.Tests;

[Collection("Localization")]
public class ModeSwitchingTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppLanguage _origLang;

    public ModeSwitchingTests()
    {
        _origLang = AppLocalizer.Preference;
        AppLocalizer.SetLanguage(AppLanguage.Korean);
        _tempDir = Path.Combine(Path.GetTempPath(), "DropWipeUiTests_" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void SegmentedControl_SwitchesModesAndRespectsLock()
    {
        RunOnSta(() =>
        {
            using var seg = new SegmentedControl { Size = new System.Drawing.Size(180, 28) };
            WipeMode? lastEvent = null;
            seg.ModeChanged += (_, m) => lastEvent = m;

            Assert.Equal(WipeMode.File, seg.SelectedMode);

            seg.SelectMode(WipeMode.Drive);
            Assert.Equal(WipeMode.Drive, seg.SelectedMode);
            Assert.Equal(WipeMode.Drive, lastEvent);

            // When locked during processing, mode switching must be ignored.
            seg.IsLocked = true;
            seg.SelectMode(WipeMode.File);
            Assert.Equal(WipeMode.Drive, seg.SelectedMode);

            seg.IsLocked = false;
            seg.SelectMode(WipeMode.File);
            Assert.Equal(WipeMode.File, seg.SelectedMode);
            Assert.Equal(WipeMode.File, lastEvent);
        });
    }

    [Fact]
    public void MainForm_SwitchesBetweenFileAndDriveModes_AndPersistsLastMode()
    {
        RunOnSta(() =>
        {
            var store = new SettingsStore(_tempDir);
            var settings = new AppSettings { LastMode = WipeMode.File };

            using var form = new MainForm(settings, store, 0)
            {
                ShowInTaskbar = false,
                Opacity = 0
            };
            form.Show();
            Application.DoEvents();

            var seg = form.Controls.OfType<SegmentedControl>().Single();
            var fileView = form.Controls.OfType<FileModeView>().Single();
            var driveView = form.Controls.OfType<DriveModeView>().Single();

            Assert.Equal(WipeMode.File, form.CurrentMode);
            Assert.True(fileView.Visible);
            Assert.False(driveView.Visible);

            // Switch to Drive mode via SegmentedControl
            seg.SelectMode(WipeMode.Drive);
            Application.DoEvents();
            Assert.Equal(WipeMode.Drive, form.CurrentMode);
            Assert.False(fileView.Visible);
            Assert.True(driveView.Visible);
            Assert.Equal(WipeMode.Drive, store.Load().LastMode);

            // Drive mode TRIM checkbox defaults to true and syncs with SettingsView
            var settingsView = form.Controls.OfType<SettingsView>().Single();
            var driveTrimChk = FindDescendant<CheckBox>(driveView, c => c.AccessibleName == "드라이브 정리 시 TRIM 실행");
            var settingsTrimChk = FindDescendant<CheckBox>(settingsView, c => c.Text.Contains("TRIM(Deallocate)"));
            Assert.NotNull(driveTrimChk);
            Assert.NotNull(settingsTrimChk);
            Assert.True(driveTrimChk!.Checked);
            Assert.True(settingsTrimChk!.Checked);

            driveTrimChk.Checked = false;
            Assert.False(settings.TrimAfterDriveWipe);
            Assert.False(settingsTrimChk.Checked);
            Assert.False(store.Load().TrimAfterDriveWipe);

            settingsTrimChk.Checked = true;
            Assert.True(settings.TrimAfterDriveWipe);
            Assert.True(driveTrimChk.Checked);

            // Switch back to File mode via MainForm.SwitchMode
            form.SwitchMode(WipeMode.File);
            Application.DoEvents();
            Assert.Equal(WipeMode.File, form.CurrentMode);
            Assert.Equal(WipeMode.File, seg.SelectedMode);
            Assert.True(fileView.Visible);
            Assert.False(driveView.Visible);
            Assert.Equal(WipeMode.File, store.Load().LastMode);

            form.Close();
        });
    }

    [Fact]
    public void AppIconRenderer_ProducesValidMultiResolutionIco()
    {
        string icoPath = Path.Combine(_tempDir, "DropWipe.ico");
        string pngPath = Path.Combine(_tempDir, "DropWipe_256.png");
        AppIconRenderer.SaveMultiResolutionIco(icoPath, pngPath);

        Assert.True(File.Exists(icoPath));
        Assert.True(new FileInfo(icoPath).Length > 10_000);
        Assert.True(File.Exists(pngPath));

        using var icon16 = new System.Drawing.Icon(icoPath, 16, 16);
        using var icon48 = new System.Drawing.Icon(icoPath, 48, 48);
        Assert.Equal(16, icon16.Width);
        Assert.Equal(48, icon48.Width);
    }

    [Fact]
    public void SettingsView_LegacyToggle_RevealsSchneier7AndGutmann35()
    {
        RunOnSta(() =>
        {
            var store = new SettingsStore(_tempDir);
            var settings = new AppSettings { ShowLegacyAlgorithms = false };
            using var view = new SettingsView(settings, store) { Size = new System.Drawing.Size(308, 400) };

            var driveCombo = FindDescendant<ComboBox>(view, c => c.AccessibleName == "드라이브 모드 알고리즘");
            var legacyToggle = FindDescendant<CheckBox>(view, c => c.Text.Contains("레거시 알고리즘"));

            Assert.NotNull(driveCombo);
            Assert.NotNull(legacyToggle);
            Assert.Equal(4, driveCombo!.Items.Count);

            legacyToggle!.Checked = true;
            Assert.True(settings.ShowLegacyAlgorithms);
            Assert.Equal(6, driveCombo.Items.Count);
            Assert.Contains(driveCombo.Items.Cast<object>(), i => i.ToString()!.Contains("Gutmann 35회"));
            Assert.Contains(driveCombo.Items.Cast<object>(), i => i.ToString()!.Contains("Schneier"));

            var trimToggle = FindDescendant<CheckBox>(view, c => c.Text.Contains("TRIM(Deallocate)"));
            Assert.NotNull(trimToggle);
            Assert.True(trimToggle!.Checked);
            trimToggle.Checked = false;
            Assert.False(settings.TrimAfterDriveWipe);
            Assert.False(store.Load().TrimAfterDriveWipe);

            var adminBtn = FindDescendant<AccentButton>(view, b => b.AccessibleName == "관리자 권한으로 실행");
            Assert.NotNull(adminBtn);
            Assert.True(adminBtn!.Enabled);
            Assert.Equal("관리자 권한으로 다시 실행", adminBtn.Text);

            using var elevatedView = new SettingsView(settings, store, isElevated: true) { Size = new System.Drawing.Size(308, 400) };
            var elevatedBtn = FindDescendant<AccentButton>(elevatedView, b => b.AccessibleName == "관리자 권한으로 실행");
            Assert.NotNull(elevatedBtn);
            Assert.False(elevatedBtn!.Enabled);
            Assert.Equal("관리자 권한으로 실행 중", elevatedBtn.Text);
        });
    }

    [Fact]
    public void MainForm_AlwaysOnTop_SyncsPinButtonSettingsAndTopMost()
    {
        RunOnSta(() =>
        {
            var store = new SettingsStore(_tempDir);
            var settings = new AppSettings { AlwaysOnTop = false };

            using var form = new MainForm(settings, store, 0)
            {
                ShowInTaskbar = false,
                Opacity = 0
            };
            form.Show();
            Application.DoEvents();

            var pinBtn = FindDescendant<CaptionButton>(form, b => b.AccessibleName == "항상 위에 표시");
            var settingsView = form.Controls.OfType<SettingsView>().Single();
            var chkTop = FindDescendant<CheckBox>(settingsView, c => c.Text == "항상 위에 표시");

            Assert.NotNull(pinBtn);
            Assert.NotNull(chkTop);
            Assert.False(form.TopMost);
            Assert.False(pinBtn!.IsToggled);
            Assert.False(chkTop!.Checked);

            // Toggle via titlebar / MainForm API
            form.SetAlwaysOnTop(true);
            Assert.True(form.TopMost);
            Assert.True(pinBtn.IsToggled);
            Assert.True(chkTop.Checked);
            Assert.True(store.Load().AlwaysOnTop);

            // Toggle off via SettingsView switch
            chkTop.Checked = false;
            Assert.False(form.TopMost);
            Assert.False(pinBtn.IsToggled);
            Assert.False(store.Load().AlwaysOnTop);

            form.Close();
        });
    }

    private static T? FindDescendant<T>(Control root, Func<T, bool> predicate) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T match && predicate(match))
                return match;
            var nested = FindDescendant(c, predicate);
            if (nested is not null)
                return nested;
        }
        return null;
    }

    private static void RunOnSta(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
}
