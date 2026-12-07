using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using DropWipe.App.Theme;

namespace DropWipe.App.Controls;

public sealed class CaptionButton : Control
{
    private bool _hovered;
    private bool _pressed;
    private bool _toggled;
    private bool _isClose;
    private string _glyph = "";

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
    public string Glyph
    {
        get => _glyph;
        set { _glyph = value; Invalidate(); }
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
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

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

        using (var bgBrush = new SolidBrush(bg))
        {
            g.FillRectangle(bgBrush, ClientRectangle);
        }

        float iconPx = UiScale.PxF(this, _glyph is "\uE713" or "\uE718" or "\uE840" ? 13.5f : 10f);
        using var font = ThemeManager.CreateIconFont(iconPx);
        TextRenderer.DrawText(
            g,
            _glyph,
            font,
            ClientRectangle,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
