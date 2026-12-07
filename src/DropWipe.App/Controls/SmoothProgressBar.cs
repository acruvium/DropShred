using System.ComponentModel;
using System.Drawing.Drawing2D;
using DropWipe.App.Theme;

namespace DropWipe.App.Controls;

/// <summary>
/// Smoothly interpolated 6 px rounded progress bar (section 6.6).
/// </summary>
public sealed class SmoothProgressBar : Control
{
    private readonly System.Windows.Forms.Timer _animTimer;
    private float _targetValue;
    private float _displayValue;

    public SmoothProgressBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);

        AccessibleName = "삭제 진행률";
        AccessibleRole = AccessibleRole.ProgressBar;

        _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _animTimer.Tick += (_, _) =>
        {
            float diff = _targetValue - _displayValue;
            if (Math.Abs(diff) < 0.25f)
            {
                _displayValue = _targetValue;
                _animTimer.Stop();
            }
            else
            {
                _displayValue += diff * 0.35f;
            }
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _targetValue;
        set
        {
            float clamped = Math.Clamp(value, 0f, 100f);
            if (Math.Abs(_targetValue - clamped) < 0.01f) return;

            _targetValue = clamped;
            if (!ThemeManager.AnimationsEnabled || clamped < _displayValue)
            {
                _displayValue = clamped;
                _animTimer.Stop();
                Invalidate();
            }
            else if (!_animTimer.Enabled)
            {
                _animTimer.Start();
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _animTimer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var theme = ThemeManager.Current;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var bg = new SolidBrush(theme.Background))
            g.FillRectangle(bg, ClientRectangle);

        float radius = Height / 2f;
        var trackRect = new RectangleF(0, 0, Width, Height);
        using (var trackPath = UiScale.CreateRoundedRect(trackRect, radius))
        using (var trackBrush = new SolidBrush(theme.ProgressTrack))
        {
            g.FillPath(trackBrush, trackPath);
        }

        if (_displayValue > 0.1f)
        {
            float fillW = Math.Max(Height, Width * (_displayValue / 100f));
            fillW = Math.Min(fillW, Width);
            var fillRect = new RectangleF(0, 0, fillW, Height);
            using var fillPath = UiScale.CreateRoundedRect(fillRect, radius);
            using var fillBrush = new SolidBrush(theme.Accent);
            g.FillPath(fillBrush, fillPath);
        }
    }
}
