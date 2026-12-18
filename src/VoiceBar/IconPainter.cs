using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace VoiceBar;

/// <summary>What the widget shows.</summary>
public sealed record Indicators(bool Connected, bool Muted, bool Camera, bool Screen, bool Deafened = false);

/// <summary>Draws the icons with the icon font that ships with Windows (no image files needed).</summary>
internal static class IconPainter
{
    // Segoe Fluent Icons (Windows 11) / Segoe MDL2 Assets (Windows 10) share these code points,
    // except the crossed-out microphone, which only exists in Segoe Fluent Icons.
    private const string Microphone = "\uE720";
    private static string MicOff => IconFont.Value.Name == "Segoe Fluent Icons" ? "\uF781" : "\uEC54";
    private const string Headphones = "\uE7F6";
    private const string Camera = "\uE714";
    private const string Screen = "\uEC15";

    public static readonly Color MutedColor = Color.FromArgb(255, 237, 66, 69);
    private static readonly Lazy<FontFamily> IconFont = new(FindIconFont);

    private static FontFamily FindIconFont()
    {
        using var installed = new InstalledFontCollection();
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            var family = installed.Families.FirstOrDefault(f => f.Name == name);
            if (family != null) return new FontFamily(family.Name);
        }
        return FontFamily.GenericSansSerif;
    }

    /// <summary>Returns a 32-bit premultiplied ARGB bitmap with the icons in a row.</summary>
    public static Bitmap Paint(Indicators state, int iconPx, Color foreground, bool background)
    {
        var glyphs = new List<(string Glyph, Color Color)>
        {
            (state.Muted ? MicOff : Microphone,
             !state.Connected ? Color.FromArgb(110, foreground) : state.Muted ? MutedColor : foreground),
        };
        if (state.Connected && state.Deafened) glyphs.Add((Headphones, MutedColor));
        if (state.Connected && state.Camera) glyphs.Add((Camera, foreground));
        if (state.Connected && state.Screen) glyphs.Add((Screen, foreground));

        int gap = Math.Max(2, iconPx / 3);
        int pad = background ? Math.Max(4, iconPx / 3) : 1;
        int width = pad * 2 + glyphs.Count * iconPx + (glyphs.Count - 1) * gap;
        int height = pad * 2 + iconPx;

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        if (background)
        {
            using var bg = new SolidBrush(Color.FromArgb(170, 20, 20, 24));
            using var path = RoundedRect(new RectangleF(0, 0, width, height), height / 2f);
            g.FillPath(bg, path);
        }

        float x = pad;
        foreach (var (glyph, color) in glyphs)
        {
            var box = new RectangleF(x, pad, iconPx, iconPx);
            if (glyph == Headphones) DrawCrossedGlyph(g, glyph, color, box); // the font has no crossed-out headphones
            else DrawGlyph(g, glyph, color, box);
            x += iconPx + gap;
        }
        return bmp;
    }

    /// <summary>Small icon for the notification area (tray).</summary>
    public static Icon TrayIcon(Indicators state, int sizePx, Color foreground)
    {
        using var bmp = new Bitmap(sizePx, sizePx, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var color = !state.Connected ? Color.Gray : state.Muted ? MutedColor : foreground;
            DrawGlyph(g, state.Muted ? MicOff : Microphone, color, new RectangleF(0, 0, sizePx, sizePx));
        }
        var handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            Native.DestroyIcon(handle);
        }
    }

    private static void DrawGlyph(Graphics g, string glyph, Color color, RectangleF box)
    {
        using var path = new GraphicsPath();
        path.AddString(glyph, IconFont.Value, (int)FontStyle.Regular, box.Height, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        // Scale the glyph to fit the box and center it.
        float scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height) * 0.92f;
        using var m = new Matrix();
        m.Translate(box.X + box.Width / 2, box.Y + box.Height / 2);
        m.Scale(scale, scale);
        m.Translate(-(bounds.X + bounds.Width / 2), -(bounds.Y + bounds.Height / 2));
        path.Transform(m);

        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>Draws a glyph with a diagonal line through it, with a small gap around the line.</summary>
    private static void DrawCrossedGlyph(Graphics g, string glyph, Color color, RectangleF box)
    {
        int size = (int)Math.Ceiling(box.Width);
        using var layer = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var lg = Graphics.FromImage(layer))
        {
            lg.SmoothingMode = SmoothingMode.AntiAlias;
            lg.Clear(Color.Transparent);
            DrawGlyph(lg, glyph, color, new RectangleF(0, 0, size, size));

            float w = Math.Max(1.5f, size / 10f);
            var a = new PointF(size * 0.1f, size * 0.1f);
            var b = new PointF(size * 0.9f, size * 0.9f);
            lg.CompositingMode = CompositingMode.SourceCopy;
            using (var gap = new Pen(Color.Transparent, w * 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                lg.DrawLine(gap, a, b);
            lg.CompositingMode = CompositingMode.SourceOver;
            using var pen = new Pen(color, w) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            lg.DrawLine(pen, a, b);
        }
        g.DrawImage(layer, box.X, box.Y, size, size);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
