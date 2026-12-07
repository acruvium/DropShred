using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Theme;
using DropWipe.Core.Drives;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.App.Controls;

public sealed class DriveListEntry
{
    public required DriveTargetInfo Info { get; init; }
    public bool Checked { get; set; }
    public bool IsRunning { get; set; }
    public DriveItemRunState RunState { get; set; }
    public double RunPercent { get; set; }
    public string? CompletedNote { get; set; }
}

/// <summary>
/// Scrollable rounded card listing eligible drives (spec 6.4, FR-20..FR-29).
/// </summary>
public sealed class DriveListControl : Control
{
    private readonly VScrollBar _vScroll;
    private readonly List<DriveListEntry> _items = [];
    private int _hoverIndex = -1;
    private bool _isLocked;

    public event EventHandler? SelectionChanged;

    public DriveListControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        TabStop = true;
        AccessibleName = "드라이브 목록";
        AccessibleRole = AccessibleRole.List;

        _vScroll = new VScrollBar
        {
            Dock = DockStyle.Right,
            Visible = false
        };
        _vScroll.ValueChanged += (_, _) => Invalidate();
        Controls.Add(_vScroll);
    }

    public IReadOnlyList<DriveListEntry> Items => _items;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            _isLocked = value;
            Invalidate();
        }
    }

    public void SetDrives(IReadOnlyList<DriveTargetInfo> drives)
    {
        var previousChecked = _items
            .Where(i => i.Checked)
            .Select(i => i.Info.RootPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _items.Clear();
        foreach (var d in drives)
        {
            _items.Add(new DriveListEntry
            {
                Info = d,
                Checked = previousChecked.Contains(d.RootPath)
            });
        }

        UpdateScrollBar();
        Invalidate();
    }

    public IReadOnlyList<DriveTargetInfo> GetCheckedDrives() =>
        _items.Where(i => i.Checked).Select(i => i.Info).ToList();

    public void ClearCompletedNotes()
    {
        foreach (var item in _items)
            item.CompletedNote = null;
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBar();
    }

    private int RowHeight => UiScale.Px(this, 39f);

    private void UpdateScrollBar()
    {
        int totalH = _items.Count * RowHeight;
        int viewH = Math.Max(1, Height - 2);
        if (totalH > viewH)
        {
            _vScroll.Maximum = totalH;
            _vScroll.LargeChange = viewH;
            _vScroll.SmallChange = RowHeight;
            _vScroll.Value = Math.Min(_vScroll.Value, Math.Max(0, totalH - viewH));
            _vScroll.Visible = true;
        }
        else
        {
            _vScroll.Visible = false;
            _vScroll.Value = 0;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_vScroll.Visible)
        {
            int next = _vScroll.Value - Math.Sign(e.Delta) * RowHeight;
            int maxVal = Math.Max(0, _vScroll.Maximum - _vScroll.LargeChange);
            _vScroll.Value = Math.Clamp(next, 0, maxVal);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = HitTestRow(e.Y);
        if (_hoverIndex != idx)
        {
            _hoverIndex = idx;
            Cursor = !_isLocked && idx >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverIndex = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_isLocked || e.Button != MouseButtons.Left) return;

        int idx = HitTestRow(e.Y);
        if (idx >= 0 && idx < _items.Count)
        {
            ClearCompletedNotes();
            _items[idx].Checked = !_items[idx].Checked;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private int HitTestRow(int y)
    {
        int scrollY = _vScroll.Visible ? _vScroll.Value : 0;
        int adjustedY = y - 1 + scrollY;
        if (adjustedY < 0) return -1;
        int idx = adjustedY / RowHeight;
        return idx >= 0 && idx < _items.Count ? idx : -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (var bgClear = new SolidBrush(theme.Background))
            g.FillRectangle(bgClear, ClientRectangle);

        float radius = UiScale.PxF(this, 12f);
        var cardRect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);

        using var cardPath = UiScale.CreateRoundedRect(cardRect, radius);
        using (var cardBrush = new SolidBrush(theme.Surface))
            g.FillPath(cardBrush, cardPath);

        if (_items.Count == 0)
        {
            using var fEmpty = ThemeManager.CreateFont(UiScale.PxF(this, 12f));
            TextRenderer.DrawText(
                g,
                AppLocalizer.T("선택할 수 있는 드라이브가 없습니다", "No eligible drives available", "没有可用的驱动器", "沒有可用的磁碟機", "利用可能なドライブがありません", "Keine geeigneten Laufwerke verfügbar"),
                fEmpty,
                ClientRectangle,
                theme.TextSecondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            var oldClip = g.Clip;
            g.SetClip(cardPath);

            int scrollY = _vScroll.Visible ? _vScroll.Value : 0;
            int contentW = Width - (_vScroll.Visible ? _vScroll.Width : 0);
            int rowH = RowHeight;
            int padX = UiScale.Px(this, 12f);
            int cbSize = UiScale.Px(this, 16f);
            int gap = UiScale.Px(this, 10f);

            using var fBold = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
            using var fReg = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Regular);
            using var fSub = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);
            using var fSubBold = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Bold);

            for (int i = 0; i < _items.Count; i++)
            {
                int y = 1 + i * rowH - scrollY;
                if (y + rowH < 0 || y > Height) continue;

                var entry = _items[i];
                var rowRect = new Rectangle(0, y, contentW, rowH);

                if (!_isLocked && i == _hoverIndex)
                {
                    Color hov = theme.IsDark ? Color.FromArgb(46, 46, 52) : Color.FromArgb(248, 248, 251);
                    using var hb = new SolidBrush(hov);
                    g.FillRectangle(hb, rowRect);
                }

                // Divider between rows
                if (i < _items.Count - 1)
                {
                    using var divPen = new Pen(theme.Divider, 1f);
                    g.DrawLine(divPen, 1, y + rowH - 1, contentW - 2, y + rowH - 1);
                }

                // Checkbox
                int cbY = y + (rowH - cbSize) / 2;
                var cbRect = new RectangleF(padX, cbY, cbSize, cbSize);
                DrawCheckbox(g, cbRect, entry.Checked, !_isLocked, theme);

                // Drive letter + Label
                int textX = padX + cbSize + gap;
                bool dimRow = _isLocked && !entry.Checked;
                Color primaryColor = dimRow ? theme.TextSecondary : theme.TextPrimary;

                string letter = entry.Info.DriveLetter;
                Size letterSz = TextRenderer.MeasureText(g, letter, fBold, Size.Empty, TextFormatFlags.NoPadding);
                var letterRect = new Rectangle(textX, y, letterSz.Width + 4, rowH);
                TextRenderer.DrawText(g, letter, fBold, letterRect, primaryColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);

                // Right-aligned info/status first so label truncates cleanly
                int rightMargin = contentW - padX;
                int rightUsedW = DrawRightStatus(g, entry, y, rowH, rightMargin, fSub, fSubBold, theme);

                int labelX = letterRect.Right + UiScale.Px(this, 6f);
                int labelW = Math.Max(10, rightMargin - rightUsedW - labelX - UiScale.Px(this, 6f));
                var labelRect = new Rectangle(labelX, y, labelW, rowH);
                TextRenderer.DrawText(
                    g,
                    entry.Info.DisplayLabel,
                    fReg,
                    labelRect,
                    primaryColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }

            g.Clip = oldClip;
        }

        using (var borderPen = new Pen(theme.Border, 1f))
            g.DrawPath(borderPen, cardPath);
    }

    private int DrawRightStatus(
        Graphics g,
        DriveListEntry entry,
        int y,
        int rowH,
        int rightX,
        Font fSub,
        Font fSubBold,
        ThemeColors theme)
    {
        if (entry.IsRunning)
        {
            string statusText;
            Color color;
            Font font = fSub;

            if (!entry.Checked)
            {
                statusText = AppLocalizer.T("선택 안 함", "Not selected", "未选择", "未選取", "未選択", "Nicht ausgewählt");
                color = theme.TextSecondary;
            }
            else
            {
                switch (entry.RunState)
                {
                    case DriveItemRunState.Wiping:
                        int pct = (int)Math.Round(entry.RunPercent);
                        statusText = AppLocalizer.T($"채우는 중 {pct}%", $"Filling {pct}%", $"填充中 {pct}%", $"填充中 {pct}%", $"書込中 {pct}%", $"Füllen {pct}%");
                        color = theme.Accent;
                        font = fSubBold;
                        break;
                    case DriveItemRunState.Completed:
                        statusText = AppLocalizer.T("완료", "Done", "完成", "完成", "完了", "Fertig");
                        color = theme.Success;
                        font = fSubBold;
                        break;
                    case DriveItemRunState.Failed:
                        statusText = AppLocalizer.T("실패", "Failed", "失败", "失敗", "失敗", "Fehler");
                        color = theme.Warning;
                        break;
                    case DriveItemRunState.Cancelled:
                        statusText = AppLocalizer.T("중지됨", "Stopped", "已停止", "已停止", "停止", "Gestoppt");
                        color = theme.TextSecondary;
                        break;
                    default:
                        statusText = AppLocalizer.T("대기", "Queued", "等待中", "等待中", "待機中", "Wartend");
                        color = theme.TextSecondary;
                        break;
                }
            }

            Size sz = TextRenderer.MeasureText(g, statusText, font, Size.Empty, TextFormatFlags.NoPadding);
            var r = new Rectangle(rightX - sz.Width, y, sz.Width, rowH);
            TextRenderer.DrawText(g, statusText, font, r, color, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            return sz.Width;
        }

        if (!string.IsNullOrEmpty(entry.CompletedNote))
        {
            Size sz = TextRenderer.MeasureText(g, entry.CompletedNote, fSubBold, Size.Empty, TextFormatFlags.NoPadding);
            var r = new Rectangle(rightX - sz.Width, y, sz.Width, rowH);
            TextRenderer.DrawText(g, entry.CompletedNote, fSubBold, r, theme.Success, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
            return sz.Width;
        }

        string rest = AppLocalizer.T(
            $" · 여유 {entry.Info.FormattedFreeSpace}",
            $" · Free {entry.Info.FormattedFreeSpace}",
            $" · 可用 {entry.Info.FormattedFreeSpace}",
            $" · 可用 {entry.Info.FormattedFreeSpace}",
            $" · 空き {entry.Info.FormattedFreeSpace}",
            $" · Frei {entry.Info.FormattedFreeSpace}");
        string media = entry.Info.MediaTypeLabel;

        Size restSz = TextRenderer.MeasureText(g, rest, fSub, Size.Empty, TextFormatFlags.NoPadding);
        Font mediaFont = entry.Info.MediaType == DriveMediaType.Ssd ? fSubBold : fSub;
        Size mediaSz = TextRenderer.MeasureText(g, media, mediaFont, Size.Empty, TextFormatFlags.NoPadding);

        var restRect = new Rectangle(rightX - restSz.Width, y, restSz.Width, rowH);
        TextRenderer.DrawText(g, rest, fSub, restRect, theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);

        var mediaRect = new Rectangle(restRect.Left - mediaSz.Width, y, mediaSz.Width, rowH);
        Color mediaColor = entry.Info.MediaType == DriveMediaType.Ssd ? theme.Warning : theme.TextSecondary;
        TextRenderer.DrawText(g, media, mediaFont, mediaRect, mediaColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);

        return restSz.Width + mediaSz.Width;
    }

    private static void DrawCheckbox(Graphics g, RectangleF rect, bool isChecked, bool enabled, ThemeColors theme)
    {
        float radius = rect.Width * 0.22f;
        using var path = UiScale.CreateRoundedRect(rect, radius);

        if (isChecked)
        {
            Color fill = enabled ? theme.Accent : Color.FromArgb(140, theme.Accent);
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);

            using var checkPen = new Pen(theme.AccentButtonText, Math.Max(1.6f, rect.Width * 0.12f))
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            g.DrawLines(checkPen,
            [
                new PointF(rect.X + rect.Width * 0.24f, rect.Y + rect.Height * 0.52f),
                new PointF(rect.X + rect.Width * 0.43f, rect.Y + rect.Height * 0.71f),
                new PointF(rect.X + rect.Width * 0.77f, rect.Y + rect.Height * 0.31f)
            ]);
        }
        else
        {
            using var pen = new Pen(enabled ? theme.TextSecondary : theme.Border, 1.3f);
            g.DrawPath(pen, path);
        }
    }
}
