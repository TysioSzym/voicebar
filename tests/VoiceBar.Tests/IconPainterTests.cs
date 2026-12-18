using System.Drawing;
using System.Drawing.Imaging;
using Xunit;

namespace VoiceBar.Tests;

public class IconPainterTests
{
    [Fact]
    public void Only_microphone_when_nothing_else_is_on()
    {
        using var one = IconPainter.Paint(new Indicators(true, false, false, false), 20, Color.White, background: false);
        using var all = IconPainter.Paint(new Indicators(true, true, true, true, Deafened: true), 20, Color.White, background: false);
        Assert.True(all.Width > one.Width * 3);
        Assert.Equal(one.Height, all.Height);
    }

    [Fact]
    public void Disconnected_hides_extra_icons()
    {
        using var off = IconPainter.Paint(new Indicators(false, true, true, true, Deafened: true), 20, Color.White, background: false);
        using var one = IconPainter.Paint(new Indicators(true, false, false, false), 20, Color.White, background: false);
        Assert.Equal(one.Width, off.Width);
    }

    /// <summary>Set VOICEBAR_ICON_PREVIEW to a folder to save preview images for a visual check.</summary>
    [Fact]
    public void Saves_preview_when_asked()
    {
        var folder = Environment.GetEnvironmentVariable("VOICEBAR_ICON_PREVIEW");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        var states = new[]
        {
            new Indicators(true, false, false, false),
            new Indicators(true, true, false, false),
            new Indicators(true, true, true, true, Deafened: true),
            new Indicators(false, false, false, false),
        };
        for (int i = 0; i < states.Length; i++)
        {
            using var bmp = IconPainter.Paint(states[i], 32, Color.White, background: i == 2);
            using var canvas = new Bitmap(bmp.Width + 16, bmp.Height + 16);
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.FromArgb(32, 32, 32));
                g.DrawImage(bmp, 8, 8);
            }
            canvas.Save(Path.Combine(folder, $"icons{i}.png"), ImageFormat.Png);
        }
    }
}
