using System.Drawing;
using Xunit;

namespace VoiceBar.Tests;

public class LayoutTests
{
    [Fact]
    public void Taskbar_right_anchor_sits_left_of_tray()
    {
        var p = Layout.InTaskbar(new Size(1920, 48), trayStart: 1700, new Size(40, 16), TaskbarAnchor.Right, offset: 8);
        Assert.Equal(new Point(1700 - 8 - 40, 16), p);
    }

    [Fact]
    public void Taskbar_right_anchor_uses_bar_end_when_tray_unknown()
    {
        var p = Layout.InTaskbar(new Size(1920, 48), trayStart: -1, new Size(40, 16), TaskbarAnchor.Right, offset: 100);
        Assert.Equal(1920 - 100 - 40, p.X);
    }

    [Fact]
    public void Taskbar_left_anchor_and_clamping()
    {
        Assert.Equal(12, Layout.InTaskbar(new Size(1920, 48), 1700, new Size(40, 16), TaskbarAnchor.Left, 12).X);
        Assert.Equal(1880, Layout.InTaskbar(new Size(1920, 48), -1, new Size(40, 16), TaskbarAnchor.Left, 5000).X);
        Assert.Equal(0, Layout.InTaskbar(new Size(1920, 48), 1700, new Size(40, 16), TaskbarAnchor.Right, 5000).X);
    }

    [Fact]
    public void Vertical_taskbar_places_along_height()
    {
        var p = Layout.InTaskbar(new Size(60, 1080), trayStart: 900, new Size(16, 40), TaskbarAnchor.Right, offset: 10);
        Assert.Equal(new Point(22, 900 - 10 - 40), p);
    }

    [Theory]
    [InlineData(0, 0, 1920, 0)]
    [InlineData(1, 0, 3840 - 50, 0)]
    [InlineData(0, 1, 1920, 1080 - 20)]
    [InlineData(0.5, 0.5, 1920 + 935, 530)]
    public void Overlay_fractions_on_second_monitor(double fx, double fy, int x, int y)
    {
        var monitor = new Rectangle(1920, 0, 1920, 1080);
        Assert.Equal(new Point(x, y), Layout.OnMonitor(monitor, new Size(50, 20), fx, fy));
    }

    [Fact]
    public void Overlay_fractions_round_trip_and_survive_resolution_change()
    {
        var monitor = new Rectangle(0, 0, 1920, 1080);
        var widget = new Size(40, 24);
        var (fx, fy) = Layout.ToFractions(monitor, widget, new Point(1800, 30));
        Assert.Equal(new Point(1800, 30), Layout.OnMonitor(monitor, widget, fx, fy));

        // Same relative place on a 1280x960 game resolution, still fully on screen.
        var p = Layout.OnMonitor(new Rectangle(0, 0, 1280, 960), widget, fx, fy);
        Assert.InRange(p.X, 1150, 1280 - 40);
        Assert.InRange(p.Y, 0, 960 - 24);
    }

    [Fact]
    public void Dragging_is_kept_inside_monitor()
    {
        var r = Layout.KeepInside(new Rectangle(-30, 2000, 50, 20), new Rectangle(0, 0, 1920, 1080));
        Assert.Equal(new Rectangle(0, 1060, 50, 20), r);
    }

    [Fact]
    public void Full_screen_detection()
    {
        var monitor = new Rectangle(0, 0, 1920, 1080);
        Assert.True(Layout.CoversMonitor(new Rectangle(0, 0, 1920, 1080), monitor));
        Assert.True(Layout.CoversMonitor(new Rectangle(-8, -8, 1936, 1096), monitor));
        Assert.False(Layout.CoversMonitor(new Rectangle(0, 0, 1920, 1032), monitor)); // maximized, taskbar visible
    }

    [Fact]
    public void Skips_other_widgets_next_to_tray()
    {
        // battery widget 1510-1582 right next to the tray at 1584, unrelated widget far away
        var end = Layout.SkipNeighbours(1584, [(1510, 1582), (1400, 1450), (200, 300)]);
        Assert.Equal(1510, end); // 1400-1450 is not adjacent to 1510 (gap 60), so it is ignored
    }

    [Fact]
    public void Chains_adjacent_widgets()
    {
        Assert.Equal(1450, Layout.SkipNeighbours(1584, [(1510, 1582), (1450, 1505)]));
        Assert.Equal(1584, Layout.SkipNeighbours(1584, [(100, 200)]));
    }

    [Fact]
    public void Dpi_scaling() => Assert.Equal(24, Layout.Scale(16, 144));
    [Fact]
    public void Left_side_skips_the_weather_button_and_neighbours()
    {
        Assert.Equal(198, Layout.SkipFromStart(0, [(8, 198), (900, 950)]));
        Assert.Equal(260, Layout.SkipFromStart(0, [(200, 260), (8, 198)]));
        Assert.Equal(0, Layout.SkipFromStart(0, [(1300, 1500)]));
    }
}
