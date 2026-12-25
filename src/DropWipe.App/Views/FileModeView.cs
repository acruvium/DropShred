using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Algorithms;
using DropWipe.Core.Files;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;
using DropWipe.Core.Settings;

namespace DropWipe.App.Views;

public sealed class FileModeView : UserControl
{
    private readonly DropZone _dropZone;
    private readonly ProgressView _progressView;
    private readonly ResultView _resultView;
    private readonly FileWiper _fileWiper = new();

    private AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly bool _isElevated;

    private FileWiper.Session? _activeSession;
    private CancellationTokenSource? _cts;
    private int _pendingAddedCount;
    private int _lastCompletedItems;
    private int _lastTotalItems;
    private readonly List<string> _nextPaths = []; // dropped while the finished session was still closing

    public event EventHandler<bool>? BusyStateChanged;

    public FileModeView(AppSettings settings, SettingsStore settingsStore, bool isElevated)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _isElevated = isElevated;

        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        _dropZone = new DropZone { IsElevated = isElevated };
        _dropZone.PathsDropped += (_, paths) => HandlePaths(paths);
        _dropZone.Click += (_, _) => OpenFilePicker();

        _progressView = new ProgressView { Visible = false };
        _progressView.StopRequested += (_, _) => RequestStop();

        _resultView = new ResultView { Visible = false };
        _resultView.Dismissed += (_, _) => LayoutControls();

        Controls.AddRange([_dropZone, _progressView, _resultView]);
        RefreshAlgorithmLabel();
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    public bool IsBusy => _activeSession is not null;

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        RefreshAlgorithmLabel();
    }

    public void RefreshAlgorithmLabel()
    {
        if (IsBusy) return;
        var alg = AlgorithmCatalog.GetById(_settings.FileAlgorithmId);
        _dropZone.IsCompact = false;
        _dropZone.PrimaryText = AppLocalizer.T(
            "파일이나 폴더를 여기에 놓으세요",
            "Drop files or folders here",
            "将文件或文件夹拖放到此处",
            "將檔案或資料夾拖放到此處",
            "ファイルやフォルダをここにドロップ",
            "Dateien oder Ordner hier ablegen");
        _dropZone.BadgeText = alg.LocalizedShortName;
        _dropZone.SecondaryText = AppLocalizer.T(
            "놓는 즉시 삭제",
            "Wipe immediately on drop",
            "拖放后立即擦除",
            "拖放後立即抹除",
            "ドロップ後すぐ消去",
            "Sofortiges Löschen");
    }

    private static string QueuedText(int count) => AppLocalizer.T(
        $"대기 중 **{count:N0}**개",
        $"**{count:N0}** queued",
        $"等待中 **{count:N0}** 项",
        $"等待中 **{count:N0}** 項",
        $"待機中 **{count:N0}**件",
        $"**{count:N0}** in Warteschlange");

    public void ApplyLocalization()
    {
        _progressView.ApplyLocalization();
        RefreshAlgorithmLabel();
    }

    public void HandlePaths(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;

        if (_activeSession is not null)
        {
            if (!_activeSession.EnqueuePaths(paths))
                _nextPaths.AddRange(paths);
            _pendingAddedCount += paths.Count;
            int remaining = Math.Max(_pendingAddedCount, _lastTotalItems - _lastCompletedItems);
            _dropZone.SecondaryText = QueuedText(remaining);
            return;
        }

        StartNewSession(paths);
    }

    public void RequestStop()
    {
        if (_cts is { IsCancellationRequested: false })
        {
            _progressView.MarkStopping();
            _cts.Cancel();
        }
    }

    private void OpenFilePicker()
    {
        using var ofd = new OpenFileDialog
        {
            Title = AppLocalizer.T("완전 삭제할 파일 선택", "Select files to wipe", "选择要彻底擦除的文件", "選取要徹底抹除的檔案", "完全消去するファイルを選択", "Dateien zum Löschen auswählen"),
            Multiselect = true,
            DereferenceLinks = false, // Spec FR-16: do not resolve .lnk targets!
            CheckFileExists = true
        };

        if (ofd.ShowDialog(FindForm()) == DialogResult.OK && ofd.FileNames.Length > 0)
        {
            HandlePaths(ofd.FileNames);
        }
    }

    private async void StartNewSession(IReadOnlyList<string> initialPaths)
    {
        _resultView.Clear();
        _pendingAddedCount = 0;
        _lastCompletedItems = 0;
        _lastTotalItems = initialPaths.Count;

        _cts = new CancellationTokenSource();
        var alg = AlgorithmCatalog.GetById(_settings.FileAlgorithmId);

        var progress = new Progress<WipeProgress>(p =>
        {
            if (IsDisposed) return;
            _lastCompletedItems = p.CompletedItems;
            _lastTotalItems = p.TotalItems;
            _progressView.UpdateProgress(p);
            int waiting = Math.Max(0, p.TotalItems - p.CompletedItems);
            _dropZone.SecondaryText = QueuedText(waiting);
        });

        _activeSession = _fileWiper.CreateSession(alg, _settings, progress, _cts.Token);

        _dropZone.IsCompact = true;
        _dropZone.PrimaryText = AppLocalizer.T(
            "더 놓으면 대기열에 추가됩니다",
            "Drop more to add to queue",
            "继续拖放可添加到队列",
            "繼續拖放可加入佇列",
            "追加ドロップでキューに追加",
            "Weitere zum Einreihen ablegen");
        _dropZone.SecondaryText = QueuedText(initialPaths.Count);
        _progressView.Reset();
        _progressView.Visible = true;
        LayoutControls();
        BusyStateChanged?.Invoke(this, true);

        WipeResult result;
        try
        {
            // Enqueue initial paths on background thread so large folders don't freeze UI
            var session = _activeSession;
            result = await Task.Run(async () =>
            {
                session.EnqueuePaths(initialPaths);
                var runTask = session.RunAsync();
                // Keep session open for dynamic drops until idle or cancelled?
                // Wait: once initial queue drains, complete adding unless user dropped more!
                // Wait: if user drops during execution, EnqueuePaths runs before RunAsync finishes.
                // Actually, let's check: when initial EnqueuePaths completes, if we mark CompleteAdding right away,
                // any drop arriving while RunAsync is still wiping files IS picked up in ExecuteLoopAsync!
                // Wait: in ExecuteLoopAsync, `_workQueue.IsEmpty && _completedAdding` only breaks when `_workQueue` is empty!
                // So calling CompleteAdding() after initial EnqueuePaths means:
                // while files are wiping, new drops enqueue into _workQueue and get processed in the next iteration!
                session.CompleteAdding();
                return await runTask.ConfigureAwait(false);
            });
        }
        finally
        {
            _activeSession = null;
            _cts?.Dispose();
            _cts = null;
        }

        if (_settings.EnableLog)
        {
            _settingsStore.AppendOperationLog(WipeMode.File, alg.Id, result);
        }

        _progressView.Visible = false;
        RefreshAlgorithmLabel();
        _resultView.SetResult(result);
        LayoutControls();
        BusyStateChanged?.Invoke(this, false);

        if (_nextPaths.Count > 0)
        {
            string[] next = [.. _nextPaths];
            _nextPaths.Clear();
            StartNewSession(next);
        }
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
            int progH = _progressView.PreferredHeight;
            int progGap = UiScale.Px(this, 10f);
            int dropH = Math.Max(UiScale.Px(this, 60f), Height - progH - progGap);
            _dropZone.Bounds = new Rectangle(0, 0, Width, dropH);
            _progressView.Bounds = new Rectangle(0, dropH + progGap, Width, progH);
            _resultView.Visible = false;
        }
        else if (_resultView.Visible)
        {
            int resH = UiScale.Px(this, 20f);
            int dropH = Math.Max(UiScale.Px(this, 80f), Height - resH - gap / 2);
            _dropZone.Bounds = new Rectangle(0, 0, Width, dropH);
            _resultView.Bounds = new Rectangle(0, dropH + gap / 2, Width, resH);
        }
        else
        {
            _dropZone.Bounds = new Rectangle(0, 0, Width, Height);
        }
    }

    public void ApplyTheme()
    {
        var theme = ThemeManager.Current;
        BackColor = theme.Background;
        _dropZone.Invalidate();
        _progressView.ApplyTheme();
        _resultView.Invalidate();
    }
}

