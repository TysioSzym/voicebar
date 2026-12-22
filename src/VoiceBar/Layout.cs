using System.Drawing;

namespace VoiceBar;

/// <summary>Pure position math (unit tested).</summary>
public static class Layout
{
    /// <summary>
    /// Position of the widget inside the taskbar client area.
    /// <paramref name="trayStart"/> is where the notification area begins (x for a horizontal bar,
    /// y for a vertical one), or -1 when unknown.
    /// </summary>
    public static Point InTaskbar(Size taskbar, int trayStart, Size widget, TaskbarAnchor anchor, int offset,
        int start = 0)
    {
        bool vertical = taskbar.Height > taskbar.Width;
        int length = vertical ? taskbar.Height : taskbar.Width;
        int thickness = vertical ? taskbar.Width : taskbar.Height;
        int along = vertical ? widget.Height : widget.Width;
        int across = vertical ? widget.Width : widget.Height;

        int end = trayStart > 0 && trayStart <= length ? trayStart : length;
        int pos = anchor == TaskbarAnchor.Right ? end - offset - along : start + offset;
        pos = Math.Clamp(pos, 0, Math.Max(0, length - along));
        int center = Math.Max(0, (thickness - across) / 2);

        return vertical ? new Point(center, pos) : new Point(pos, center);
    }

    /// <summary>
    /// Moves the end point left past other apps' widgets that sit right next to it
    /// (e.g. a battery monitor beside the clock), so the icons never cover them.
    /// </summary>
    public static int SkipNeighbours(int end, IEnumerable<(int Start, int End)> others, int tolerance = 12)
    {
        var list = others.ToList();
        bool moved = true;
        while (moved)
        {
            moved = false;
            foreach (var (start, stop) in list)
            {
                if (start < end && stop >= end - tolerance && stop <= end + tolerance)
                {
                    end = start;
                    moved = true;
                }
            }
        }
        return end;
    }

    /// <summary>
    /// The mirror of <see cref="SkipNeighbours"/> for the left side: moves the start point right past
    /// widgets (weather, other apps) that sit there.
    /// </summary>
    public static int SkipFromStart(int start, IEnumerable<(int Start, int End)> others, int tolerance = 12)
    {
        var list = others.ToList();
        bool moved = true;
        while (moved)
        {
            moved = false;
            foreach (var (from, to) in list)
            {
                if (to > start && from <= start + tolerance)
                {
                    start = to;
                    moved = true;
                }
            }
        }
        return start;
    }

    /// <summary>
    /// Position of the overlay on a monitor (screen coordinates). fx/fy are fractions of the free
    /// space: 0 = left/top edge, 1 = right/bottom edge, so the overlay never leaves the screen.
    /// </summary>
    public static Point OnMonitor(Rectangle monitor, Size widget, double fx, double fy)
    {
        int freeX = Math.Max(0, monitor.Width - widget.Width);
        int freeY = Math.Max(0, monitor.Height - widget.Height);
        return new Point(
            monitor.Left + (int)Math.Round(Math.Clamp(fx, 0, 1) * freeX),
            monitor.Top + (int)Math.Round(Math.Clamp(fy, 0, 1) * freeY));
    }

    /// <summary>Inverse of <see cref="OnMonitor"/>: fractions for a window dropped at <paramref name="topLeft"/>.</summary>
    public static (double X, double Y) ToFractions(Rectangle monitor, Size widget, Point topLeft)
    {
        int freeX = monitor.Width - widget.Width;
        int freeY = monitor.Height - widget.Height;
        double fx = freeX > 0 ? (topLeft.X - monitor.Left) / (double)freeX : 0;
        double fy = freeY > 0 ? (topLeft.Y - monitor.Top) / (double)freeY : 0;
        return (Math.Clamp(fx, 0, 1), Math.Clamp(fy, 0, 1));
    }

    /// <summary>Keeps a rectangle being dragged inside the monitor.</summary>
    public static Rectangle KeepInside(Rectangle window, Rectangle monitor)
    {
        int x = Math.Clamp(window.X, monitor.Left, Math.Max(monitor.Left, monitor.Right - window.Width));
        int y = Math.Clamp(window.Y, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - window.Height));
        return new Rectangle(x, y, window.Width, window.Height);
    }

    /// <summary>True when a window covers the whole monitor (full-screen game or video).</summary>
    public static bool CoversMonitor(Rectangle window, Rectangle monitor) =>
        window.Left <= monitor.Left && window.Top <= monitor.Top &&
        window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;

    public static int Scale(int logicalPx, int dpi) => (int)Math.Round(logicalPx * dpi / 96.0);
}
