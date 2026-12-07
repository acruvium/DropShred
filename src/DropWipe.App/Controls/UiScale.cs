using System.Drawing.Drawing2D;
using DropWipe.Core.Localization;

namespace DropWipe.App.Controls;

internal static class UiScale
{
    public static int Px(Control c, float logicalPx)
    {
        float scale = c.DeviceDpi / 96f;
        return (int)Math.Round(logicalPx * scale);
    }

    public static float PxF(Control c, float logicalPx)
    {
        return logicalPx * (c.DeviceDpi / 96f);
    }

    public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0.1f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var arc = new RectangleF(bounds.Location, new SizeF(d, d));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - d;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - d;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Blends <paramref name="color"/> over <paramref name="background"/> (CSS-style opacity).</summary>
    public static Color Fade(Color color, Color background, float opacity) => Color.FromArgb(
        (int)Math.Round(background.R + (color.R - background.R) * opacity),
        (int)Math.Round(background.G + (color.G - background.G) * opacity),
        (int)Math.Round(background.B + (color.B - background.B) * opacity));

    private const TextFormatFlags RunFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

    /// <summary>Measures a single line in which **marked** runs use <paramref name="emphasis"/>.</summary>
    public static int MeasureEmphasisLine(IDeviceContext dc, string text, Font regular, Font emphasis)
    {
        string[] runs = text.Split("**");
        int width = 0;
        for (int i = 0; i < runs.Length; i++)
        {
            if (runs[i].Length > 0)
                width += TextRenderer.MeasureText(dc, runs[i], i % 2 == 1 ? emphasis : regular, Size.Empty, RunFlags).Width;
        }
        return width;
    }

    /// <summary>
    /// Draws a single line in which **marked** runs use the emphasis font and color
    /// (design: "대기 중 <b>44,263</b>개"). Runs past <paramref name="maxRight"/> are ellipsized.
    /// </summary>
    public static void DrawEmphasisLine(
        IDeviceContext dc, string text, Font regular, Font emphasis,
        Color regularColor, Color emphasisColor, int x, int y, int height, int maxRight)
    {
        string[] runs = text.Split("**");
        for (int i = 0; i < runs.Length && x < maxRight; i++)
        {
            if (runs[i].Length == 0) continue;
            bool emphasized = i % 2 == 1;
            Font font = emphasized ? emphasis : regular;
            int w = TextRenderer.MeasureText(dc, runs[i], font, Size.Empty, RunFlags).Width;
            var rect = new Rectangle(x, y, Math.Min(w, maxRight - x), height);
            TextRenderer.DrawText(dc, runs[i], font, rect, emphasized ? emphasisColor : regularColor,
                RunFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            x += w;
        }
    }

    /// <summary>Draws a fully rounded pill badge and returns its width.</summary>
    public static int DrawBadge(Graphics g, Control owner, string text, Font font, Color fill, Color textColor, int x, int centerY, float padX = 7f, float padY = 1f)
    {
        Size sz = TextRenderer.MeasureText(g, text, font, Size.Empty, RunFlags);
        int w = sz.Width + Px(owner, padX) * 2;
        int h = sz.Height + Px(owner, padY) * 2;
        var rect = new Rectangle(x, centerY - h / 2, w, h);
        using (var path = CreateRoundedRect(rect, h / 2f))
        using (var brush = new SolidBrush(fill))
            g.FillPath(brush, path);
        TextRenderer.DrawText(g, text, font, rect, textColor,
            RunFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return w;
    }

    public static int MeasureBadge(IDeviceContext dc, Control owner, string text, Font font, float padX = 7f) =>
        TextRenderer.MeasureText(dc, text, font, Size.Empty, RunFlags).Width + Px(owner, padX) * 2;

    public static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "0 MB/s";
        const double MB = 1024.0 * 1024.0;
        const double KB = 1024.0;
        if (bytesPerSecond >= MB) return $"{bytesPerSecond / MB:0.#} MB/s";
        if (bytesPerSecond >= KB) return $"{bytesPerSecond / KB:0.#} KB/s";
        return $"{bytesPerSecond:0} B/s";
    }

    public static string FormatEta(TimeSpan? eta)
    {
        if (eta is null)
            return AppLocalizer.T("계산 중", "Estimating", "计算中", "計算中", "計算中", "Berechne");

        var t = eta.Value;
        if (t.TotalHours >= 1)
        {
            int h = (int)t.TotalHours;
            return AppLocalizer.T(
                $"{h}시간 {t.Minutes}분 남음",
                $"{h}h {t.Minutes}m left",
                $"剩余 {h} 小时 {t.Minutes} 分钟",
                $"剩餘 {h} 小時 {t.Minutes} 分鐘",
                $"残り {h}時間 {t.Minutes}分",
                $"Noch {h} Std. {t.Minutes} Min.");
        }
        if (t.TotalMinutes >= 1)
        {
            int m = (int)t.TotalMinutes;
            return AppLocalizer.T(
                $"{m}분 {t.Seconds}초 남음",
                $"{m}m {t.Seconds}s left",
                $"剩余 {m} 分 {t.Seconds} 秒",
                $"剩餘 {m} 分 {t.Seconds} 秒",
                $"残り {m}分 {t.Seconds}秒",
                $"Noch {m} Min. {t.Seconds} Sek.");
        }
        int s = Math.Max(1, (int)Math.Ceiling(t.TotalSeconds));
        return AppLocalizer.T(
            $"{s}초 남음",
            $"{s}s left",
            $"剩余 {s} 秒",
            $"剩餘 {s} 秒",
            $"残り {s}秒",
            $"Noch {s} Sek.");
    }

    public static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed.TotalHours >= 1)
        {
            int h = (int)elapsed.TotalHours;
            return AppLocalizer.T($"{h}시간 {elapsed.Minutes}분", $"{h}h {elapsed.Minutes}m", $"{h} 小时 {elapsed.Minutes} 分", $"{h} 小時 {elapsed.Minutes} 分", $"{h}時間 {elapsed.Minutes}分", $"{h} Std. {elapsed.Minutes} Min.");
        }
        if (elapsed.TotalMinutes >= 1)
        {
            int m = (int)elapsed.TotalMinutes;
            return AppLocalizer.T($"{m}분 {elapsed.Seconds}초", $"{m}m {elapsed.Seconds}s", $"{m} 分 {elapsed.Seconds} 秒", $"{m} 分 {elapsed.Seconds} 秒", $"{m}分 {elapsed.Seconds}秒", $"{m} Min. {elapsed.Seconds} Sek.");
        }
        if (elapsed.TotalSeconds >= 1)
        {
            return AppLocalizer.T($"{elapsed.TotalSeconds:0.#}초", $"{elapsed.TotalSeconds:0.#}s", $"{elapsed.TotalSeconds:0.#} 秒", $"{elapsed.TotalSeconds:0.#} 秒", $"{elapsed.TotalSeconds:0.#}秒", $"{elapsed.TotalSeconds:0.#} Sek.");
        }
        return AppLocalizer.T("1초 미만", "<1s", "不到 1 秒", "不到 1 秒", "1秒未満", "<1 Sek.");
    }
}

