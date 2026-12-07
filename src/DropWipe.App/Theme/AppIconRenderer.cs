using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DropWipe.App.Theme;

/// <summary>
/// Renders the DropWipe application icon and titlebar badge across DPIs and multi-resolution ICO frames.
/// </summary>
public static class AppIconRenderer
{
    private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        float d = Math.Min(r * 2f, Math.Min(w, h));
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void DrawIcon(Graphics g, RectangleF bounds, bool includeOuterShadow = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        float size = Math.Min(bounds.Width, bounds.Height);
        float s = size / 256f;
        float ox = bounds.X;
        float oy = bounds.Y;
        float pad = includeOuterShadow ? 12f * s : 0f;
        float boxW = size - 2f * pad;
        float radius = (includeOuterShadow ? 52f : 56f) * s;

        if (includeOuterShadow && size >= 32f)
        {
            using var sp = CreateRoundedRect(ox + pad, oy + pad + 4f * s, boxW, boxW, radius);
            using var sb = new SolidBrush(Color.FromArgb(42, 0, 0, 0));
            g.FillPath(sb, sp);
        }

        // Rich Windows 11 Fluent blue gradient squircle
        using (var bgPath = CreateRoundedRect(ox + pad, oy + pad, boxW, boxW, radius))
        using (var grad = new LinearGradientBrush(
            new PointF(ox + pad, oy + pad),
            new PointF(ox + pad + boxW, oy + pad + boxW),
            Color.FromArgb(255, 36, 150, 243),
            Color.FromArgb(255, 9, 68, 128)))
        {
            grad.InterpolationColors = new ColorBlend
            {
                Colors =
                [
                    Color.FromArgb(255, 36, 150, 243),
                    Color.FromArgb(255, 15, 108, 189),
                    Color.FromArgb(255, 9, 68, 128)
                ],
                Positions = [0.0f, 0.52f, 1.0f]
            };
            g.FillPath(grad, bgPath);
        }

        // Subtle inner glass highlight border
        float penStroke = Math.Max(0.8f, 3f * s);
        using (var hlPath = CreateRoundedRect(
            ox + pad + penStroke * 0.5f,
            oy + pad + penStroke * 0.5f,
            boxW - penStroke,
            boxW - penStroke,
            Math.Max(1f, radius - penStroke * 0.5f)))
        using (var hlPen = new Pen(Color.FromArgb(72, 255, 255, 255), penStroke))
        {
            g.DrawPath(hlPen, hlPath);
        }

        // Document upper body with folded corner
        float dl = ox + 64f * s;
        float dt = oy + 44f * s;
        float dr = ox + 192f * s;
        float db = oy + 144f * s;
        float fold = 36f * s;
        float cr = 12f * s;

        using (var docPath = new GraphicsPath())
        {
            docPath.AddArc(dl, dt, cr * 2, cr * 2, 180, 90);
            docPath.AddLine(dl + cr, dt, dr - fold, dt);
            docPath.AddLine(dr - fold, dt, dr, dt + fold);
            docPath.AddLine(dr, dt + fold, dr, db);
            docPath.AddLine(dr, db, dl, db);
            docPath.CloseFigure();

            using var docBrush = new SolidBrush(Color.FromArgb(252, 255, 255, 255));
            g.FillPath(docBrush, docPath);
        }

        using (var foldPath = new GraphicsPath())
        {
            foldPath.AddLine(dr - fold, dt, dr, dt + fold);
            foldPath.AddLine(dr, dt + fold, dr - fold, dt + fold);
            foldPath.CloseFigure();
            using var foldBrush = new SolidBrush(Color.FromArgb(255, 189, 220, 248));
            g.FillPath(foldBrush, foldPath);
        }

        // Crisp downward drop arrow inside document
        using (var arrowPen = new Pen(Color.FromArgb(255, 15, 108, 189), Math.Max(1.4f, 13f * s))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            float cx = ox + 128f * s;
            g.DrawLine(arrowPen, cx, oy + 76f * s, cx, oy + 122f * s);
            g.DrawLines(arrowPen,
            [
                new PointF(ox + 102f * s, oy + 102f * s),
                new PointF(cx, oy + 125f * s),
                new PointF(ox + 154f * s, oy + 102f * s)
            ]);
        }

        // Shredded / wiped dissolving strips below the document cut
        (float x, float y, float w, float h, int a)[] bars =
        [
            (64f,  156f, 36f, 15f, 245),
            (110f, 156f, 36f, 15f, 245),
            (156f, 156f, 36f, 15f, 245),
            (72f,  179f, 28f, 13f, 190),
            (114f, 179f, 28f, 13f, 190),
            (156f, 179f, 28f, 13f, 190),
            (84f,  200f, 20f, 11f, 125),
            (118f, 200f, 20f, 11f, 125),
            (152f, 200f, 20f, 11f, 125)
        ];

        foreach (var b in bars)
        {
            using var br = new SolidBrush(Color.FromArgb(b.a, 255, 255, 255));
            using var bp = CreateRoundedRect(ox + b.x * s, oy + b.y * s, b.w * s, b.h * s, Math.Max(0.8f, 4.5f * s));
            g.FillPath(br, bp);
        }
    }

    public static Bitmap RenderBitmap(int size, bool includeOuterShadow = true)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        DrawIcon(g, new RectangleF(0, 0, size, size), includeOuterShadow);
        return bmp;
    }

    public static void SaveMultiResolutionIco(string icoPath, string? previewPngPath = null)
    {
        int[] sizes = [16, 24, 32, 48, 64, 256];
        var frames = new List<(int Size, byte[] Data)>(sizes.Length);

        foreach (int sz in sizes)
        {
            using var bmp = RenderBitmap(sz, includeOuterShadow: sz >= 32);
            if (sz == 256)
            {
                if (!string.IsNullOrEmpty(previewPngPath))
                    bmp.Save(previewPngPath, ImageFormat.Png);
                frames.Add((sz, ToPngBytes(bmp)));
            }
            else
            {
                frames.Add((sz, ToDibBytes(bmp)));
            }
        }

        string? dir = Path.GetDirectoryName(icoPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = File.Create(icoPath);
        using var bw = new BinaryWriter(fs);
        bw.Write((short)0);
        bw.Write((short)1);
        bw.Write((short)frames.Count);

        int offset = 6 + 16 * frames.Count;
        foreach (var f in frames)
        {
            bw.Write(f.Size >= 256 ? (byte)0 : (byte)f.Size);
            bw.Write(f.Size >= 256 ? (byte)0 : (byte)f.Size);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((short)1);
            bw.Write((short)32);
            bw.Write(f.Data.Length);
            bw.Write(offset);
            offset += f.Data.Length;
        }

        foreach (var f in frames)
            bw.Write(f.Data);
    }

    private static byte[] ToDibBytes(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        bw.Write(40);
        bw.Write(w);
        bw.Write(h * 2);
        bw.Write((short)1);
        bw.Write((short)32);
        bw.Write(0);
        bw.Write(w * h * 4);
        bw.Write(0);
        bw.Write(0);
        bw.Write(0);
        bw.Write(0);

        for (int y = h - 1; y >= 0; y--)
        {
            for (int x = 0; x < w; x++)
            {
                Color c = bmp.GetPixel(x, y);
                bw.Write(c.B);
                bw.Write(c.G);
                bw.Write(c.R);
                bw.Write(c.A);
            }
        }

        int rowBytes = ((w + 31) / 32) * 4;
        bw.Write(new byte[rowBytes * h]);
        bw.Flush();
        return ms.ToArray();
    }

    private static byte[] ToPngBytes(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }
}

