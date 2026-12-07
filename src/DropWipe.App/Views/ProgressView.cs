using System.ComponentModel;
using DropWipe.App.Controls;
using DropWipe.App.Theme;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.App.Views;

/// <summary>
/// Progress block shared by File Mode and Drive Mode (spec 6.3, 6.4).
/// File mode: large percentage, item counts, speed/ETA and the current item below the bar.
/// Drive mode (<see cref="IsCompact"/>): one summary line above the bar.
/// </summary>
public sealed class ProgressView : UserControl
{
    private readonly AccentButton _btnStop;
    private readonly SmoothProgressBar _progressBar;
    private bool _isCompact;

    private int _percent;
    private string _counts = "";   // runs wrapped in ** are drawn bold in the primary color
    private string _rate = "";
    private string _currentItem = "";

    public event EventHandler? StopRequested;

    public ProgressView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        _btnStop = new AccentButton
        {
            Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp"),
            IsSecondaryStyle = true,
            AccessibleName = AppLocalizer.T("작업 중지", "Stop job", "停止任务", "停止工作", "処理を停止", "Vorgang stoppen")
        };
        _btnStop.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);

        _progressBar = new SmoothProgressBar();

        Controls.AddRange([_btnStop, _progressBar]);
        ApplyButtonStyle();
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            _isCompact = value;
            ApplyButtonStyle();
            LayoutControls();
            Invalidate();
        }
    }

    /// <summary>Height of the block in the design: 70 px (file) / 34 px (drive) at 100%.</summary>
    public int PreferredHeight => UiScale.Px(this, _isCompact ? 34f : 70f);

    private int RowHeight => UiScale.Px(this, _isCompact ? 22f : 34f);

    private void ApplyButtonStyle()
    {
        _btnStop.CornerRadius = _isCompact ? 6f : 8f;
        _btnStop.TextSize = _isCompact ? 12f : 13f;
    }

    public void Reset()
    {
        _percent = 0;
        _counts = AppLocalizer.T("준비 중...", "Preparing...", "准备中...", "準備中...", "準備中...", "Vorbereitung...");
        _rate = "";
        _currentItem = "";
        _progressBar.Value = 0;
        _btnStop.Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp");
        _btnStop.Enabled = true;
        LayoutControls();
        Invalidate();
    }

    public void ApplyLocalization()
    {
        _btnStop.Text = AppLocalizer.T("중지", "Stop", "停止", "停止", "停止", "Stopp");
        _btnStop.AccessibleName = AppLocalizer.T("작업 중지", "Stop job", "停止任务", "停止工作", "処理を停止", "Vorgang stoppen");
        LayoutControls();
    }

    public void UpdateProgress(WipeProgress progress)
    {
        _percent = progress.PercentComplete;
        _progressBar.Value = _percent;

        if (_isCompact)
        {
            // Drive mode counts drives and names the one in progress ("1 / 2").
            int current = Math.Min(progress.CompletedItems + 1, progress.TotalItems);
            _counts = $"**{current:N0} / {progress.TotalItems:N0}**";
        }
        else
        {
            _counts = $"**{progress.CompletedItems:N0}** / {progress.TotalItems:N0}";
            _currentItem = progress.TotalPasses > 1
                ? $"[{progress.CurrentPass}/{progress.TotalPasses}] {progress.CurrentItemName}"
                : progress.CurrentItemName;
        }
        _rate = $"{UiScale.FormatSpeed(progress.BytesPerSecond)} · {UiScale.FormatEta(progress.EstimatedRemaining)}";

        AccessibleDescription = $"{_percent}% · {_counts.Replace("**", "")} · {_rate}";
        Invalidate();
    }

    public void MarkStopping()
    {
        _btnStop.Enabled = false;
        _counts = AppLocalizer.T("중지 중...", "Stopping...", "正在停止...", "正在停止...", "停止中...", "Wird gestoppt...");
        _rate = "";
        Invalidate();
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
        int rowH = RowHeight;
        int btnH = UiScale.Px(this, _isCompact ? 22f : 30f);
        int btnPad = UiScale.Px(this, _isCompact ? 10f : 14f);
        using (var font = ThemeManager.CreateFont(UiScale.PxF(this, _btnStop.TextSize), FontStyle.Bold))
        {
            int btnW = TextRenderer.MeasureText(_btnStop.Text, font, Size.Empty, TextFormatFlags.NoPadding).Width + btnPad * 2;
            _btnStop.Bounds = new Rectangle(Width - btnW, (rowH - btnH) / 2, btnW, btnH);
        }

        int gap = UiScale.Px(this, _isCompact ? 4f : 6f);
        _progressBar.Bounds = new Rectangle(0, rowH + gap, Width, UiScale.Px(this, 8f));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        using (var bg = new SolidBrush(theme.Background))
            g.FillRectangle(bg, ClientRectangle);

        const TextFormatFlags Line = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        int rowH = RowHeight;
        int textRight = _btnStop.Left - UiScale.Px(this, 8f);

        if (_isCompact)
        {
            // "38%  1 / 2 · 118 MB/s · 2시간 13분 남음"
            using var fPct = ThemeManager.CreateFont(UiScale.PxF(this, 18f), FontStyle.Bold);
            string pct = $"{_percent}%";
            int pctW = TextRenderer.MeasureText(g, pct, fPct, Size.Empty, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, pct, fPct, new Rectangle(0, 0, pctW, rowH), theme.Accent, Line);

            using var fText = ThemeManager.CreateFont(UiScale.PxF(this, 12f));
            using var fBold = ThemeManager.CreateFont(UiScale.PxF(this, 12f), FontStyle.Bold);
            string line = _rate.Length > 0 ? $"{_counts} · {_rate}" : _counts;
            UiScale.DrawEmphasisLine(g, line, fText, fBold, theme.TextSecondary, theme.TextPrimary,
                pctW + UiScale.Px(this, 8f), 0, rowH, textRight);
            return;
        }

        // Large "45%" with a smaller percent sign on the same baseline.
        using var fNum = ThemeManager.CreateFont(UiScale.PxF(this, 32f), FontStyle.Bold);
        using var fSign = ThemeManager.CreateFont(UiScale.PxF(this, 18f), FontStyle.Bold);
        string num = _percent.ToString();
        int numW = TextRenderer.MeasureText(g, num, fNum, Size.Empty, TextFormatFlags.NoPadding).Width;
        int signW = TextRenderer.MeasureText(g, "%", fSign, Size.Empty, TextFormatFlags.NoPadding).Width;
        float baseline = (rowH - (Ascent(fNum) + Descent(fNum))) / 2f + Ascent(fNum);
        int signX = numW + UiScale.Px(this, 1f);
        TextRenderer.DrawText(g, num, fNum, new Point(0, (int)Math.Round(baseline - Ascent(fNum))), theme.Accent, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "%", fSign, new Point(signX, (int)Math.Round(baseline - Ascent(fSign))), theme.Accent, TextFormatFlags.NoPadding);

        // Two lines: "11,869 / 56,132" and "17 MB/s · 1분 58초 남음"
        int colX = signX + signW + UiScale.Px(this, 10f);
        int line1H = UiScale.Px(this, 17f);
        int line2H = UiScale.Px(this, 15f);
        int lineGap = UiScale.Px(this, 1f);
        int colTop = (rowH - line1H - lineGap - line2H) / 2;

        using var f1 = ThemeManager.CreateFont(UiScale.PxF(this, 13.5f));
        using var f1Bold = ThemeManager.CreateFont(UiScale.PxF(this, 13.5f), FontStyle.Bold);
        UiScale.DrawEmphasisLine(g, _counts, f1, f1Bold, theme.TextSecondary, theme.TextPrimary, colX, colTop, line1H, textRight);

        using var f2 = ThemeManager.CreateFont(UiScale.PxF(this, 12f));
        TextRenderer.DrawText(g, _rate, f2,
            new Rectangle(colX, colTop + line1H + lineGap, Math.Max(0, textRight - colX), line2H), theme.TextSecondary, Line);

        // Current item below the bar.
        int itemY = _progressBar.Bottom + UiScale.Px(this, 6f);
        TextRenderer.DrawText(g, _currentItem, f2, new Rectangle(0, itemY, Width, UiScale.Px(this, 16f)), theme.TextSecondary, Line);
    }

    private static float Ascent(Font f) => f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);

    private static float Descent(Font f) => f.Size * f.FontFamily.GetCellDescent(f.Style) / f.FontFamily.GetEmHeight(f.Style);

    public void ApplyTheme()
    {
        BackColor = ThemeManager.Current.Background;
        _btnStop.Invalidate();
        _progressBar.Invalidate();
        Invalidate();
    }
}
