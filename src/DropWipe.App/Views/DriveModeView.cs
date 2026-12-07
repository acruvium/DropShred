using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Drives;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;

namespace DropWipe.App.Views;

public sealed class DriveModeView : UserControl
{
    private readonly DriveListControl _driveList;
    private readonly CheckBox _chkTrim;
    private readonly AccentButton _btnStart;
    private readonly ProgressView _progressView;
    private readonly ResultView _resultView;
    private readonly ToolTip _toolTip;
    private readonly FreeSpaceWiper _wiper = new();

    private AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private CancellationTokenSource? _cts;
    private bool _isBusy;
    private bool _suppressTrimEvent;

    public event EventHandler<bool>? BusyStateChanged;
    public event EventHandler<bool>? TrimOptionChanged;

    public DriveModeView(AppSettings settings, SettingsStore settingsStore)
    {
        _settings = settings;
        _settingsStore = settingsStore;

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        _driveList = new DriveListControl();
        _driveList.SelectionChanged += (_, _) => UpdateStartButton();

        _chkTrim = new CheckBox
        {
            Text = "TRIM",
            Checked = settings.TrimAfterDriveWipe,
            Cursor = Cursors.Hand,
            TextAlign = ContentAlignment.MiddleLeft,
            AccessibleName = AppLocalizer.T("드라이브 정리 시 TRIM 실행", "Run TRIM after drive wipe", "清理驱动器后执行 TRIM", "清理磁碟機後執行 TRIM", "ドライブ消去後に TRIM を実行", "TRIM nach Laufwerksbereinigung ausführen")
        };
        _chkTrim.CheckedChanged += (_, _) =>
        {
            if (_suppressTrimEvent) return;
            _settings.TrimAfterDriveWipe = _chkTrim.Checked;
            _settingsStore.Save(_settings);
            TrimOptionChanged?.Invoke(this, _chkTrim.Checked);
        };

        _btnStart = new AccentButton
        {
            Text = AppLocalizer.T("여유 공간 지우기", "Wipe Free Space", "擦除可用空间", "抹除可用空間", "空き領域を消去", "Freien Speicher löschen"),
            Enabled = false
        };
        _btnStart.Click += (_, _) => StartWipe();

        _toolTip = new ToolTip { AutoPopDelay = 6000, InitialDelay = 350 };
        UpdateTooltips();

        _progressView = new ProgressView { Visible = false, ShowCurrentItem = false };
        _progressView.StopRequested += (_, _) => RequestStop();

        _resultView = new ResultView { Visible = false };
        _resultView.Dismissed += (_, _) => LayoutControls();

        Controls.AddRange([_driveList, _chkTrim, _btnStart, _progressView, _resultView]);

        RefreshDrives();
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    public bool IsBusy => _isBusy;

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _suppressTrimEvent = true;
        try
        {
            _chkTrim.Checked = settings.TrimAfterDriveWipe;
        }
        finally
        {
            _suppressTrimEvent = false;
        }
    }

    public void RefreshDrives()
    {
        if (_isBusy) return;
        var drives = DriveCatalog.GetEligibleDrives();
        _driveList.SetDrives(drives);
        UpdateStartButton();
    }

    public void RequestStop()
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _progressView.MarkStopping();
            _cts.Cancel();
        }
    }

    private void UpdateTooltips()
    {
        _toolTip.SetToolTip(_btnStart, AppLocalizer.T(
            "처리 중에는 이 드라이브의 여유 공간이 거의 없어집니다",
            "Free space on the selected drive will temporarily drop near zero during wiping",
            "处理期间该驱动器的可用空间将暂时接近为零",
            "處理期間該磁碟機的可用空間將暫時接近為零",
            "処理中は対象ドライブの空き容量が一時的にほぼなくなります",
            "Während des Vorgangs sinkt der freie Speicher vorübergehend auf nahezu Null"));
        _toolTip.SetToolTip(_chkTrim, AppLocalizer.T(
            "여유 공간 덮어쓰기 후 TRIM(Deallocate) 실행",
            "Run TRIM (Deallocate) after wiping free space",
            "擦除可用空间后执行 TRIM (Deallocate)",
            "抹除可用空間後執行 TRIM (Deallocate)",
            "空き領域の上書き後に TRIM (Deallocate) を実行",
            "Nach dem Überschreiben TRIM (Deallocate) ausführen"));
    }

    public void ApplyLocalization()
    {
        _chkTrim.AccessibleName = AppLocalizer.T("드라이브 정리 시 TRIM 실행", "Run TRIM after drive wipe", "清理驱动器后执行 TRIM", "清理磁碟機後執行 TRIM", "ドライブ消去後に TRIM を実行", "TRIM nach Laufwerksbereinigung ausführen");
        UpdateTooltips();
        UpdateStartButton();
        _progressView.ApplyLocalization();
        _driveList.Invalidate();
    }

    private void UpdateStartButton()
    {
        int count = _driveList.GetCheckedDrives().Count;
        _btnStart.Enabled = count > 0 && !_isBusy;
        _btnStart.Text = count > 0
            ? AppLocalizer.T($"여유 공간 지우기 ({count}개)", $"Wipe Free Space ({count})", $"擦除可用空间 ({count})", $"抹除可用空間 ({count})", $"空き領域を消去 ({count})", $"Freien Speicher löschen ({count})")
            : AppLocalizer.T("여유 공간 지우기", "Wipe Free Space", "擦除可用空间", "抹除可用空間", "空き領域を消去", "Freien Speicher löschen");
    }

    private async void StartWipe()
    {
        var selected = _driveList.GetCheckedDrives();
        if (selected.Count == 0 || _isBusy) return;

        _resultView.Clear();
        _driveList.ClearCompletedNotes();
        _isBusy = true;
        _driveList.IsLocked = true;
        foreach (var item in _driveList.Items)
        {
            item.IsRunning = true;
            item.RunState = DriveItemRunState.Pending;
            item.RunPercent = 0;
        }
        _driveList.Invalidate();

        _chkTrim.Visible = false;
        _btnStart.Visible = false;
        _progressView.Reset();
        _progressView.Visible = true;
        LayoutControls();
        BusyStateChanged?.Invoke(this, true);

        _cts = new CancellationTokenSource();
        var alg = AlgorithmCatalog.GetById(_settings.DriveAlgorithmId);

        var progress = new Progress<WipeProgress>(p =>
        {
            if (IsDisposed) return;
            _progressView.UpdateProgress(p);
            if (p.DriveStates is not null)
            {
                foreach (var entry in _driveList.Items)
                {
                    if (p.DriveStates.TryGetValue(entry.Info.RootPath, out var st))
                    {
                        entry.RunState = st.State;
                        entry.RunPercent = st.Percent;
                    }
                }
                _driveList.Invalidate();
            }
        });

        WipeResult result;
        Dictionary<string, (DriveItemRunState State, TimeSpan? Elapsed)> finalStates = new(StringComparer.OrdinalIgnoreCase);

        var captureProgress = new Progress<WipeProgress>(p =>
        {
            ((IProgress<WipeProgress>)progress).Report(p);
            if (p.DriveStates is not null)
            {
                foreach (var kv in p.DriveStates)
                {
                    finalStates[kv.Key] = (kv.Value.State, kv.Value.Elapsed);
                }
            }
        });

        try
        {
            result = await _wiper.WipeDrivesAsync(selected, alg, _settings, captureProgress, _cts.Token);
        }
        finally
        {
            _isBusy = false;
            _cts?.Dispose();
            _cts = null;
        }

        if (_settings.EnableLog)
        {
            _settingsStore.AppendOperationLog(WipeMode.Drive, alg.Id, result);
        }

        // Refresh free space values while preserving completion notes (spec 6.4)
        var refreshed = DriveCatalog.GetEligibleDrives();
        _driveList.IsLocked = false;
        _driveList.SetDrives(refreshed);
        foreach (var entry in _driveList.Items)
        {
            entry.IsRunning = false;
            if (finalStates.TryGetValue(entry.Info.RootPath, out var st) && st.State == DriveItemRunState.Completed)
            {
                string elapsedStr = st.Elapsed is { } el ? UiScale.FormatElapsed(el) : AppLocalizer.T("완료", "Done", "完成", "完成", "完了", "Fertig");
                string doneLabel = AppLocalizer.T("완료", "Done", "完成", "完成", "完了", "Fertig");
                entry.CompletedNote = $"{doneLabel} · {elapsedStr}";
            }
        }
        _driveList.Invalidate();

        _progressView.Visible = false;
        _chkTrim.Visible = true;
        _btnStart.Visible = true;
        UpdateStartButton();
        _resultView.SetResult(result);
        LayoutControls();
        BusyStateChanged?.Invoke(this, false);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutControls();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyTheme();
        LayoutControls();
    }

    private void LayoutControls()
    {
        int gap = UiScale.Px(this, 8f);
        if (_progressView.Visible)
        {
            int progH = UiScale.Px(this, 36f);
            int listH = Math.Max(UiScale.Px(this, 80f), Height - progH - gap);
            _driveList.Bounds = new Rectangle(0, 0, Width, listH);
            _progressView.Bounds = new Rectangle(0, listH + gap, Width, progH);
            _resultView.Visible = false;
        }
        else if (_resultView.Visible)
        {
            int btnH = UiScale.Px(this, 32f);
            int trimW = UiScale.Px(this, 68f);
            int resH = UiScale.Px(this, 18f);
            int listH = Math.Max(UiScale.Px(this, 70f), Height - btnH - resH - gap);
            int rowY = listH + gap / 2;
            _driveList.Bounds = new Rectangle(0, 0, Width, listH);
            _chkTrim.Bounds = new Rectangle(0, rowY, trimW, btnH);
            _btnStart.Bounds = new Rectangle(trimW + gap, rowY, Math.Max(60, Width - trimW - gap), btnH);
            _resultView.Bounds = new Rectangle(0, _btnStart.Bottom + gap / 2, Width, resH);
        }
        else
        {
            int btnH = UiScale.Px(this, 32f);
            int trimW = UiScale.Px(this, 68f);
            int listH = Math.Max(UiScale.Px(this, 80f), Height - btnH - gap);
            int rowY = listH + gap;
            _driveList.Bounds = new Rectangle(0, 0, Width, listH);
            _chkTrim.Bounds = new Rectangle(0, rowY, trimW, btnH);
            _btnStart.Bounds = new Rectangle(trimW + gap, rowY, Math.Max(60, Width - trimW - gap), btnH);
        }
    }

    public void ApplyTheme()
    {
        var theme = ThemeManager.Current;
        BackColor = theme.Background;
        _chkTrim.Font = ThemeManager.CreateFont(UiScale.PxF(this, 12f), FontStyle.Regular);
        _chkTrim.ForeColor = theme.TextPrimary;
        _chkTrim.BackColor = theme.Background;
        _driveList.Invalidate();
        _btnStart.Invalidate();
        _progressView.ApplyTheme();
        _resultView.Invalidate();
    }
}

