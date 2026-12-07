using System.ComponentModel;
using System.Drawing.Drawing2D;
using DropWipe.App.Theme;

namespace DropWipe.App.Controls;

public enum CaptionIcon
{
    Pin,
    Settings,
    Minimize,
    Close,
    Back
}

public sealed class CaptionButton : Control
{
    private bool _hovered;
    private bool _pressed;
    private bool _toggled;
    private bool _isClose;
    private CaptionIcon _icon;

    public CaptionButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        TabStop = false;
        AccessibleRole = AccessibleRole.PushButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CaptionIcon Icon
    {
        get => _icon;
        set { _icon = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsCloseButton
    {
        get => _isClose;
        set { _isClose = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsToggled
    {
        get => _toggled;
        set { _toggled = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UseAccentWhenToggled { get; set; }

    /// <summary>Logical px radius of the hover/toggle background (0 = square titlebar button).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float CornerRadius { get; set; }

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
        if (e.Button == MouseButtons.Left)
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;

        Color bg = theme.Background;
        Color fg = theme.TextPrimary;

        if (_isClose && (_hovered || _pressed))
        {
            bg = theme.CloseHover;
            fg = Color.White;
        }
        else if (_toggled && UseAccentWhenToggled)
        {
            bg = _hovered ? theme.CaptionHover : theme.AccentSubtle;
            fg = theme.Accent;
        }
        else if (_hovered || _toggled || _pressed)
        {
            bg = theme.CaptionHover;
        }

        using (var clear = new SolidBrush(theme.Background))
            g.FillRectangle(clear, ClientRectangle);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bgBrush = new SolidBrush(bg))
        {
            if (CornerRadius > 0)
            {
                using var path = UiScale.CreateRoundedRect(new RectangleF(0, 0, Width, Height), UiScale.PxF(this, CornerRadius));
                g.FillPath(bgBrush, path);
            }
            else
            {
                g.FillRectangle(bgBrush, ClientRectangle);
            }
        }

        DrawIcon(g, fg);
    }

    // Vector icons from the design (SVG viewBox units, scaled to the current DPI).
    private void DrawIcon(Graphics g, Color color)
    {
        float viewBox = _icon switch
        {
            CaptionIcon.Minimize or CaptionIcon.Close => 10f,
            CaptionIcon.Back => 14f,
            _ => 16f
        };
        float s = UiScale.PxF(this, 1f);
        float size = viewBox * s;
        float ox = MathF.Round((Width - size) / 2f);
        float oy = MathF.Round((Height - size) / 2f);
        PointF P(float x, float y) => new(ox + x * s, oy + y * s);

        using var pen = new Pen(color, s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        switch (_icon)
        {
            case CaptionIcon.Pin:
                pen.Width = 1.3f * s;
                g.DrawPolygon(pen,
                [
                    P(9.8f, 2.2f), P(13.8f, 6.2f), P(12.2f, 6.8f), P(9.8f, 9.2f), P(10f, 11.8f),
                    P(8.8f, 13f), P(3f, 7.2f), P(4.2f, 6f), P(6.8f, 6.2f), P(9.2f, 3.8f)
                ]);
                g.DrawLine(pen, P(6.1f, 9.9f), P(2.5f, 13.5f));
                break;

            case CaptionIcon.Settings:
                pen.StartCap = pen.EndCap = LineCap.Flat;
                pen.Width = 2f * s;
                pen.DashPattern = [1.1f, 1.1f]; // SVG dasharray 2.2 2.2 in units of the 2px stroke
                DrawCircle(g, pen, P(8f, 8f), 5.6f * s);
                pen.DashStyle = DashStyle.Solid;
                pen.Width = 1.4f * s;
                DrawCircle(g, pen, P(8f, 8f), 4f * s);
                pen.Width = 1.3f * s;
                DrawCircle(g, pen, P(8f, 8f), 1.6f * s);
                break;

            case CaptionIcon.Minimize:
            {
                pen.StartCap = pen.EndCap = LineCap.Flat;
                float y = MathF.Floor(oy + 5f * s) + 0.5f;
                g.DrawLine(pen, ox, y, ox + size, y);
                break;
            }

            case CaptionIcon.Close:
                pen.StartCap = pen.EndCap = LineCap.Flat;
                g.DrawLine(pen, P(0f, 0f), P(10f, 10f));
                g.DrawLine(pen, P(10f, 0f), P(0f, 10f));
                break;

            case CaptionIcon.Back:
                pen.Width = 1.6f * s;
                g.DrawLines(pen, [P(8.5f, 2.5f), P(4f, 7f), P(8.5f, 11.5f)]);
                break;
        }
    }

    private static void DrawCircle(Graphics g, Pen pen, PointF center, float radius) =>
        g.DrawEllipse(pen, center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
}
