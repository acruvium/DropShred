using System.Drawing.Drawing2D;
using DropWipe.App.Theme;

namespace DropWipe.App.Controls;

/// <summary>
/// Settings row: label on the left, 36 x 20 switch on the right (design: Settings).
/// Still a <see cref="CheckBox"/>, so keyboard, accessibility and Checked/CheckedChanged behave as before.
/// </summary>
public sealed class ToggleSwitch : CheckBox
{
    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        using (var bg = new SolidBrush(theme.Background))
            g.FillRectangle(bg, ClientRectangle);

        float trackW = UiScale.PxF(this, 36f);
        float trackH = UiScale.PxF(this, 20f);
        float knob = UiScale.PxF(this, 16f);
        float inset = UiScale.PxF(this, 2f);
        var track = new RectangleF(Width - trackW - 1f, (Height - trackH) / 2f, trackW, trackH);

        Color trackColor = Checked ? theme.Accent : theme.ToggleOffTrack;
        Color knobColor = theme.ToggleKnob;
        if (!Enabled)
        {
            trackColor = UiScale.Fade(trackColor, theme.Background, 0.5f);
            knobColor = UiScale.Fade(knobColor, theme.Background, 0.5f);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = UiScale.CreateRoundedRect(track, trackH / 2f))
        using (var brush = new SolidBrush(trackColor))
            g.FillPath(brush, path);

        float knobX = Checked ? track.Right - inset - knob : track.X + inset;
        using (var brush = new SolidBrush(knobColor))
            g.FillEllipse(brush, knobX, track.Y + inset, knob, knob);

        var textRect = new Rectangle(0, 0, Math.Max(0, (int)track.X - UiScale.Px(this, 8f)), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? ForeColor : theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Round(RectangleF.Inflate(track, 2f, 2f)));
    }
}
