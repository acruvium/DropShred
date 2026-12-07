using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Theme;
using DropWipe.Core.Localization;

namespace DropWipe.App.Controls;

public sealed class DropZone : Control
{
    private bool _isDragOver;
    private bool _isCompact;
    private bool _isHovered;
    private bool _isElevated;
    private string _primaryText = "파일이나 폴더를 여기에 놓으세요";
    private string _secondaryText = "난수 1회 · 놓는 즉시 삭제";
    private string _dragSummary = "";

    public event EventHandler<string[]>? PathsDropped;

    public DropZone()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        AllowDrop = true;
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "파일 및 폴더 드롭 영역";
        AccessibleRole = AccessibleRole.PushButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsCompact
    {
        get => _isCompact;
        set { _isCompact = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsElevated
    {
        get => _isElevated;
        set { _isElevated = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string PrimaryText
    {
        get => _primaryText;
        set { _primaryText = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string SecondaryText
    {
        get => _secondaryText;
        set { _secondaryText = value; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _isHovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _isHovered = false;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        if (drgevent.Data?.GetDataPresent(DataFormats.FileDrop) == true &&
            drgevent.Data.GetData(DataFormats.FileDrop) is string[] paths &&
            paths.Length > 0)
        {
            drgevent.Effect = DragDropEffects.Move;
            try
            {
#pragma warning disable WFO5002
                drgevent.DropImageType = DropImageType.Move;
                drgevent.Message = AppLocalizer.T("완전 삭제", "Wipe permanently", "彻底擦除", "徹底抹除", "完全消去", "Endgültig löschen");
#pragma warning restore WFO5002
            }
            catch { }

            int fileCount = 0;
            int dirCount = 0;
            foreach (string p in paths)
            {
                if (Directory.Exists(p)) dirCount++;
                else fileCount++;
            }

            _dragSummary = (fileCount, dirCount) switch
            {
                (> 0, > 0) => AppLocalizer.T($"파일 {fileCount}개 · 폴더 {dirCount}개", $"{fileCount} files · {dirCount} folders", $"{fileCount} 个文件 · {dirCount} 个文件夹", $"{fileCount} 個檔案 · {dirCount} 個資料夾", $"ファイル {fileCount}件 · フォルダ {dirCount}件", $"{fileCount} Dateien · {dirCount} Ordner"),
                (> 0, 0) => AppLocalizer.T($"파일 {fileCount}개", $"{fileCount} files", $"{fileCount} 个文件", $"{fileCount} 個檔案", $"ファイル {fileCount}件", $"{fileCount} Dateien"),
                (0, > 0) => AppLocalizer.T($"폴더 {dirCount}개", $"{dirCount} folders", $"{dirCount} 个文件夹", $"{dirCount} 個資料夾", $"フォルダ {dirCount}件", $"{dirCount} Ordner"),
                _ => AppLocalizer.T($"{paths.Length}개 항목", $"{paths.Length} items", $"{paths.Length} 项", $"{paths.Length} 項", $"{paths.Length}件", $"{paths.Length} Elemente")
            };
            _isDragOver = true;
            Invalidate();
        }
        else
        {
            drgevent.Effect = DragDropEffects.None;
        }
    }

    protected override void OnDragOver(DragEventArgs drgevent)
    {
        base.OnDragOver(drgevent);
        if (_isDragOver)
        {
            drgevent.Effect = DragDropEffects.Move;
            try
            {
#pragma warning disable WFO5002
                drgevent.DropImageType = DropImageType.Move;
                drgevent.Message = AppLocalizer.T("완전 삭제", "Wipe permanently", "彻底擦除", "徹底抹除", "完全消去", "Endgültig löschen");
#pragma warning restore WFO5002
            }
            catch { }
        }
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        _isDragOver = false;
        _dragSummary = "";
        Invalidate();
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        _isDragOver = false;
        _dragSummary = "";
        Invalidate();

        if (drgevent.Data?.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            PathsDropped?.Invoke(this, paths);
        }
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
        float borderWidth = _isDragOver ? UiScale.PxF(this, 2f) : UiScale.PxF(this, 1.5f);
        float inset = borderWidth / 2f + 0.5f;
        var rect = new RectangleF(inset, inset, Width - inset * 2f, Height - inset * 2f);

        Color fill = _isDragOver
            ? theme.AccentSubtle
            : (_isHovered && !theme.IsDark ? Color.FromArgb(250, 250, 252) : theme.Surface);

        using (var path = UiScale.CreateRoundedRect(rect, radius))
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
            using var pen = new Pen(_isDragOver ? theme.Accent : theme.DashedBorder, borderWidth);
            if (!_isDragOver)
            {
                pen.DashStyle = DashStyle.Custom;
                pen.DashPattern = [4f, 3f];
            }
            g.DrawPath(pen, path);
        }

        // Draw document+arrow icon matching Main.dc.html
        int iconSz = UiScale.Px(this, _isCompact ? 24f : 32f);
        int gap = UiScale.Px(this, _isCompact ? 4f : 6f);
        int line1H = UiScale.Px(this, 18f);
        int line2H = UiScale.Px(this, 16f);
        int totalH = iconSz + gap + line1H + gap + line2H;
        int startY = Math.Max(UiScale.Px(this, 6f), (Height - totalH) / 2);

        Color iconColor = _isDragOver ? theme.Accent : theme.TextSecondary;
        DrawDropIcon(g, new RectangleF((Width - iconSz) / 2f, startY, iconSz, iconSz), iconColor, _isDragOver ? 1.8f : 1.6f);

        string title = _isDragOver
            ? AppLocalizer.T("놓으면 바로 삭제합니다", "Release to wipe immediately", "松开立即擦除", "放開立即抹除", "ドロップで即座に消去", "Loslassen zum sofortigen Löschen")
            : _primaryText;
        string sub = _isDragOver ? _dragSummary : _secondaryText;

        using var fTitle = ThemeManager.CreateFont(UiScale.PxF(this, 13f), FontStyle.Bold);
        using var fSub = ThemeManager.CreateFont(UiScale.PxF(this, 11.5f), FontStyle.Regular);

        int padX = UiScale.Px(this, 12f);
        var r1 = new Rectangle(padX, startY + iconSz + gap, Width - padX * 2, line1H);
        TextRenderer.DrawText(
            g,
            title,
            fTitle,
            r1,
            theme.TextPrimary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        var r2 = new Rectangle(padX, r1.Bottom + gap / 2, Width - padX * 2, line2H);
        TextRenderer.DrawText(
            g,
            sub,
            fSub,
            r2,
            theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);

        if (Focused)
        {
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4));
        }
    }

    private static void DrawDropIcon(Graphics g, RectangleF box, Color color, float strokeLogical)
    {
        float s = box.Width / 32f;
        using var pen = new Pen(color, strokeLogical * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        float x(float v) => box.X + v * s;
        float y(float v) => box.Y + v * s;

        // Document outline: M9 4 h10 l6 6 v16 a2 2 0 0 1 -2 2 H9 a2 2 0 0 1 -2 -2 V6 a2 2 0 0 1 2 -2 z
        using var doc = new GraphicsPath();
        doc.AddLine(x(9), y(4), x(19), y(4));
        doc.AddLine(x(19), y(4), x(25), y(10));
        doc.AddLine(x(25), y(10), x(25), y(26));
        doc.AddArc(x(21), y(24), 4 * s, 4 * s, 0, 90);
        doc.AddLine(x(23), y(28), x(9), y(28));
        doc.AddArc(x(7), y(24), 4 * s, 4 * s, 90, 90);
        doc.AddLine(x(7), y(26), x(7), y(6));
        doc.AddArc(x(7), y(4), 4 * s, 4 * s, 180, 90);
        doc.CloseFigure();
        g.DrawPath(pen, doc);

        // Folded corner: M19 4 v6 h6
        g.DrawLines(pen, [new PointF(x(19), y(4)), new PointF(x(19), y(10)), new PointF(x(25), y(10))]);

        // Down arrow: M16 14 v8, M12.5 18.5 L16 22 l3.5 -3.5
        g.DrawLine(pen, x(16), y(14), x(16), y(22));
        g.DrawLines(pen, [new PointF(x(12.5f), y(18.5f)), new PointF(x(16), y(22)), new PointF(x(19.5f), y(18.5f))]);
    }
}
