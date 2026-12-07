using System.ComponentModel;
using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.App.Views;

/// <summary>
/// Bottom progress strip shared by File Mode and Drive Mode (spec 6.3, 6.4).
/// </summary>
public sealed class ProgressView : UserControl
{
    private readonly Label _lblPercent;
    private readonly Label _lblMetrics;
    private readonly AccentButton _btnStop;
    private readonly SmoothProgressBar _progressBar;
    private readonly Label _lblCurrentItem;
    private bool _showCurrentItem = true;

    public event EventHandler? StopRequested;

    public ProgressView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        _lblPercent = new Label
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "0%"
        };
        _lblMetrics = new Label
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = ""
        };
        _btnStop = new AccentButton
        {
            Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp"),
            IsSecondaryStyle = true,
            AccessibleName = AppLocalizer.T("작업 중지", "Stop job", "停止任务", "停止工作", "処理を停止", "Vorgang stoppen")
        };
        _btnStop.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);

        _progressBar = new SmoothProgressBar();

        _lblCurrentItem = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = ""
        };

        Controls.AddRange([_lblPercent, _lblMetrics, _btnStop, _progressBar, _lblCurrentItem]);
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowCurrentItem
    {
        get => _showCurrentItem;
        set
        {
            _showCurrentItem = value;
            _lblCurrentItem.Visible = value;
            LayoutControls();
        }
    }

    public void Reset()
    {
        _lblPercent.Text = "0%";
        _lblMetrics.Text = AppLocalizer.T("준비 중...", "Preparing...", "准备中...", "準備中...", "準備中...", "Vorbereitung...");
        _progressBar.Value = 0;
        _lblCurrentItem.Text = "";
        _btnStop.Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp");
        _btnStop.Enabled = true;
    }

    public void ApplyLocalization()
    {
        _btnStop.Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp");
        _btnStop.AccessibleName = AppLocalizer.T("작업 중지", "Stop job", "停止任务", "停止工作", "処理を停止", "Vorgang stoppen");
    }

    public void UpdateProgress(WipeProgress progress)
    {
        int pct = progress.PercentComplete;
        _lblPercent.Text = $"{pct}%";
        _lblMetrics.Text = $"{progress.CompletedItems} / {progress.TotalItems} · {UiScale.FormatSpeed(progress.BytesPerSecond)} · {UiScale.FormatEta(progress.EstimatedRemaining)}";
        _progressBar.Value = pct;

        if (_showCurrentItem)
        {
            _lblCurrentItem.Text = progress.TotalPasses > 1
                ? $"[{progress.CurrentPass}/{progress.TotalPasses}] {progress.CurrentItemName}"
                : progress.CurrentItemName;
        }
        LayoutControls();
    }

    public void MarkStopping()
    {
        _btnStop.Enabled = false;
        _lblMetrics.Text = AppLocalizer.T("중지 중...", "Stopping...", "正在停止...", "正在停止...", "停止中...", "Wird gestoppt...");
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
        int rowH = UiScale.Px(this, 24f);
        int stopW = UiScale.Px(this, 48f);
        int barH = UiScale.Px(this, 6f);
        int gap = UiScale.Px(this, 4f);
        int itemH = UiScale.Px(this, 16f);

        int pctW = TextRenderer.MeasureText(_lblPercent.Text, _lblPercent.Font, Size.Empty, TextFormatFlags.NoPadding).Width + UiScale.Px(this, 6f);
        _lblPercent.Bounds = new Rectangle(0, 0, pctW, rowH);

        _btnStop.Bounds = new Rectangle(Width - stopW, 0, stopW, rowH);
        int metricsX = _lblPercent.Right + UiScale.Px(this, 4f);
        int metricsW = Math.Max(10, _btnStop.Left - metricsX - UiScale.Px(this, 6f));
        _lblMetrics.Bounds = new Rectangle(metricsX, 0, metricsW, rowH);

        _progressBar.Bounds = new Rectangle(0, rowH + gap, Width, barH);
        _lblCurrentItem.Bounds = new Rectangle(0, _progressBar.Bottom + gap, Width, itemH);
    }

    public void ApplyTheme()
    {
        var theme = ThemeManager.Current;
        BackColor = theme.Background;

        _lblPercent.Font = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
        _lblPercent.ForeColor = theme.TextPrimary;
        _lblPercent.BackColor = theme.Background;

        _lblMetrics.Font = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);
        _lblMetrics.ForeColor = theme.TextSecondary;
        _lblMetrics.BackColor = theme.Background;

        _lblCurrentItem.Font = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);
        _lblCurrentItem.ForeColor = theme.TextSecondary;
        _lblCurrentItem.BackColor = theme.Background;

        _btnStop.Invalidate();
        _progressBar.Invalidate();
    }
}
