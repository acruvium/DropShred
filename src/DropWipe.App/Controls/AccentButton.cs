using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Theme;

namespace DropWipe.App.Controls;

public sealed class AccentButton : Control
{
    private bool _hovered;
    private bool _pressed;

    public AccentButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSecondaryStyle { get; set; }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (Enabled && e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = false;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Enabled && e.KeyCode is Keys.Space or Keys.Enter)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (var bgClear = new SolidBrush(theme.Background))
        {
            g.FillRectangle(bgClear, ClientRectangle);
        }

        float radius = UiScale.PxF(this, IsSecondaryStyle ? 6f : 8f);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiScale.CreateRoundedRect(rect, radius);

        if (IsSecondaryStyle)
        {
            Color fill = _hovered ? theme.CaptionHover : theme.Surface;
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(theme.Border, 1f);
            g.FillPath(brush, path);
            g.DrawPath(pen, path);

            float fontSize = UiScale.PxF(this, 12f);
            using var font = ThemeManager.CreateFont(fontSize, FontStyle.Regular);
            TextRenderer.DrawText(
                g,
                Text,
                font,
                ClientRectangle,
                theme.TextPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            Color fill;
            Color fg;
            if (!Enabled)
            {
                fill = theme.SegmentTrack;
                fg = theme.TextSecondary;
            }
            else if (_pressed || _hovered)
            {
                fill = theme.AccentHover;
                fg = theme.AccentButtonText;
            }
            else
            {
                fill = theme.Accent;
                fg = theme.AccentButtonText;
            }

            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);

            float fontSize = UiScale.PxF(this, 13f);
            using var font = ThemeManager.CreateFont(fontSize, FontStyle.Bold);
            TextRenderer.DrawText(
                g,
                Text,
                font,
                ClientRectangle,
                fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        if (Focused)
        {
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -2, -2));
        }
    }
}
