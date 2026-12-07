using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Theme;
using DropWipe.Core.Jobs;
using DropWipe.Core.Localization;

namespace DropWipe.App.Controls;

public sealed class SegmentedControl : Control
{
    private WipeMode _selectedMode = WipeMode.File;
    private int _hoverIndex = -1;
    private bool _locked;

    public event EventHandler<WipeMode>? ModeChanged;

    public SegmentedControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleName = "모드 전환";
        AccessibleRole = AccessibleRole.Grouping;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WipeMode SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (_selectedMode == value) return;
            _selectedMode = value;
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsLocked
    {
        get => _locked;
        set
        {
            if (_locked == value) return;
            _locked = value;
            Cursor = _locked ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_locked) return;
        int idx = e.X < Width / 2 ? 0 : 1;
        if (_hoverIndex != idx)
        {
            _hoverIndex = idx;
            Cursor = Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverIndex = -1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_locked || e.Button != MouseButtons.Left) return;

        Focus();
        WipeMode next = e.X < Width / 2 ? WipeMode.File : WipeMode.Drive;
        SelectMode(next);
    }

    public void SelectMode(WipeMode next)
    {
        if (_locked || next == _selectedMode) return;
        _selectedMode = next;
        Invalidate();
        ModeChanged?.Invoke(this, _selectedMode);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_locked) return;

        if (e.KeyCode == Keys.Left)
        {
            SelectMode(WipeMode.File);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right)
        {
            SelectMode(WipeMode.Drive);
            e.Handled = true;
        }
        else if (e.KeyCode is Keys.Space or Keys.Enter)
        {
            SelectMode(_selectedMode == WipeMode.File ? WipeMode.Drive : WipeMode.File);
            e.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (var clearBrush = new SolidBrush(theme.Background))
        {
            g.FillRectangle(clearBrush, ClientRectangle);
        }

        float outerRadius = UiScale.PxF(this, 9f);
        float innerRadius = UiScale.PxF(this, 7f);
        int pad = UiScale.Px(this, 2f);

        // Design: the whole switch is shown at 60% opacity while a job is running.
        float opacity = _locked ? 0.6f : 1f;
        Color Faded(Color c) => UiScale.Fade(c, theme.Background, opacity);

        var trackRect = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var trackPath = UiScale.CreateRoundedRect(trackRect, outerRadius))
        using (var trackBrush = new SolidBrush(Faded(theme.SegmentTrack)))
        {
            g.FillPath(trackBrush, trackPath);
        }

        int halfW = (Width - pad * 2) / 2;
        int pillH = Height - pad * 2;
        var pillRect = _selectedMode == WipeMode.File
            ? new RectangleF(pad, pad, halfW, pillH)
            : new RectangleF(pad + halfW, pad, Width - pad * 2 - halfW, pillH);

        // Subtle pill shadow in light mode
        if (!theme.IsDark && !theme.IsHighContrast)
        {
            var shadowRect = new RectangleF(pillRect.X, pillRect.Y + 1, pillRect.Width, pillRect.Height);
            using var shadowPath = UiScale.CreateRoundedRect(shadowRect, innerRadius);
            using var shadowBrush = new SolidBrush(Color.FromArgb((int)(36 * opacity), 0, 0, 0));
            g.FillPath(shadowBrush, shadowPath);
        }

        using (var pillPath = UiScale.CreateRoundedRect(pillRect, innerRadius))
        using (var pillBrush = new SolidBrush(Faded(theme.SegmentActive)))
        {
            g.FillPath(pillBrush, pillPath);
        }

        var leftBounds = new Rectangle(pad, pad, halfW, pillH);
        var rightBounds = new Rectangle(pad + halfW, pad, Width - pad * 2 - halfW, pillH);

        float fontSize = UiScale.PxF(this, 13f);
        using var fontInactive = ThemeManager.CreateSemiboldFont(fontSize);
        using var fontActive = ThemeManager.CreateFont(fontSize, FontStyle.Bold);

        Color activeText = Faded(theme.TextPrimary);
        Color inactiveText = Faded(_hoverIndex != -1 ? theme.TextPrimary : theme.TextSecondary);

        TextRenderer.DrawText(
            g,
            AppLocalizer.T("파일", "File", "文件", "檔案", "ファイル", "Dateien"),
            _selectedMode == WipeMode.File ? fontActive : fontInactive,
            leftBounds,
            _selectedMode == WipeMode.File ? activeText : inactiveText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(
            g,
            AppLocalizer.T("드라이브", "Drive", "驱动器", "磁碟機", "ドライブ", "Laufwerk"),
            _selectedMode == WipeMode.Drive ? fontActive : fontInactive,
            rightBounds,
            _selectedMode == WipeMode.Drive ? activeText : inactiveText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        if (Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -2, -2));
        }
    }
}
