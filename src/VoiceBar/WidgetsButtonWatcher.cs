using System.Windows.Automation;

namespace VoiceBar;

/// <summary>
/// Finds the Windows widgets (weather) button on the taskbar. It is drawn by Explorer itself and has
/// no window of its own, so only UI Automation (read-only) can tell where it is.
/// Runs on its own thread: a slow answer from Explorer never stalls drawing.
/// </summary>
internal sealed class WidgetsButtonWatcher : IDisposable
{
    private readonly ManualResetEventSlim _stop = new();
    private volatile Tuple<int, int>? _span;
    private bool _errorLogged;

    public WidgetsButtonWatcher() =>
        new Thread(Run) { IsBackground = true, Name = "VoiceBar widgets button" }.Start();

    /// <summary>Left and right edge of the button in screen pixels, or null when there is none.</summary>
    public (int Left, int Right)? Span => _span is { } s ? (s.Item1, s.Item2) : null;

    public void Dispose() => _stop.Set();

    private void Run()
    {
        do
        {
            try
            {
                Query();
            }
            catch (Exception ex)
            {
                if (!_errorLogged) Log.Error("Widgets button", ex);
                _errorLogged = true;
            }
        }
        while (!_stop.Wait(2000));
    }

    private void Query()
    {
        var taskbar = Native.FindWindowW("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero) return;
        var root = AutomationElement.FromHandle(taskbar);

        var button = Find(root, "WidgetsButton");
        if (button != null)
        {
            var r = button.Current.BoundingRectangle;
            if (!r.IsEmpty && r.Width > 0) _span = Tuple.Create((int)r.Left, (int)Math.Ceiling(r.Right));
        }
        else if (Find(root, "StartButton") != null)
        {
            _span = null; // the taskbar is readable and has no widgets button: it is turned off
        }
        // Neither found (Start menu open, Explorer busy): keep the last known place.
    }

    private static AutomationElement? Find(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
}
