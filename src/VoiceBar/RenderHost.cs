using System.Drawing;
using Microsoft.Win32;

namespace VoiceBar;

/// <summary>Display options for the render thread (immutable snapshot of the settings).</summary>
public sealed record DisplayOptions(
    bool TaskbarEnabled, TaskbarAnchor TaskbarAnchor, int TaskbarOffset, int TaskbarIconSize,
    bool OverlayEnabled, double OverlayPosX, double OverlayPosY, int OverlayIconSize,
    bool OverlayPreview = false)
{
    public static DisplayOptions From(Settings s, bool preview = false) => new(
        s.TaskbarEnabled, s.TaskbarAnchor, s.TaskbarOffset, s.TaskbarIconSize,
        s.OverlayEnabled, s.OverlayPosX, s.OverlayPosY, s.OverlayIconSize, preview);
}

/// <summary>
/// Owns the two small windows (taskbar widget and full-screen overlay) on a dedicated thread.
/// That thread does nothing except drawing, so it always answers Explorer quickly.
/// The watchdog pings it; if it stops answering, the app shuts itself down.
/// </summary>
internal sealed class RenderHost : IDisposable
{
    private const int WM_REFRESH = Native.WM_APP + 1;
    private const int WM_QUIT_HOST = Native.WM_APP + 2;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile Indicators _indicators = new(false, false, false, false);
    private volatile DisplayOptions _options;
    private volatile IntPtr _control;

    public RenderHost(DisplayOptions options)
    {
        _options = options;
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "VoiceBar render" };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Window handle the watchdog pings.</summary>
    public IntPtr ControlHandle => _control;

    /// <summary>The user dropped the overlay preview at a new place (fractions, see Layout.OnMonitor). Raised on the render thread.</summary>
    public event Action<double, double>? OverlayMoved;

    /// <summary>A game runs in exclusive full-screen mode, where Windows shows no other windows. Raised on the render thread.</summary>
    public event Action? ExclusiveFullScreen;

    public void Start()
    {
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    public void Show(Indicators indicators)
    {
        _indicators = indicators;
        Post(WM_REFRESH);
    }

    public void Apply(DisplayOptions options)
    {
        _options = options;
        Post(WM_REFRESH);
    }

    public void Dispose()
    {
        Post(WM_QUIT_HOST);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Post(int msg)
    {
        var h = _control;
        if (h != IntPtr.Zero) Native.PostMessageW(h, msg, IntPtr.Zero, IntPtr.Zero);
    }

    // ---------------- render thread ----------------

    private void ThreadMain()
    {
        try
        {
            using var renderer = new Renderer(this);
            _control = renderer.ControlHandle;
            _ready.Set();
            Application.Run();
        }
        catch (Exception ex)
        {
            Log.Error("Render thread stopped", ex);
        }
        finally
        {
            _control = IntPtr.Zero;
            _ready.Set();
        }
    }

    private sealed class Renderer : IDisposable
    {
        private readonly RenderHost _host;
        private readonly ControlWindow _control;
        private readonly System.Windows.Forms.Timer _timer;
        private LayeredWindow? _taskbarWindow;
        private IntPtr _taskbarParent;
        private readonly LayeredWindow _overlay;
        private string _taskbarKey = "", _overlayKey = "";
        private bool _overlayVisible;
        private bool _lightTaskbar;
        private int _tick;
        private readonly WidgetsButtonWatcher _widgetsButton = new();
        private int _leftStart;
        private int _placedEnd = -1, _pendingEnd = -1;
        private long _pendingSince;
        private (int, int) _placedClient;

        /// <summary>
        /// Moving left (away from the clock) happens at once, moving right only after the free space
        /// has stayed free for 3 seconds. While the Start menu or search is open, other widgets and
        /// the tray briefly hide; without this the icons would jump onto them.
        /// </summary>
        private int StableEnd(int wanted, (int, int) client)
        {
            if (_placedEnd < 0 || client != _placedClient || (wanted > 0 && wanted <= _placedEnd))
            {
                _placedEnd = wanted;
                _placedClient = client;
                _pendingEnd = -1;
                return wanted;
            }
            if (wanted != _pendingEnd)
            {
                _pendingEnd = wanted;
                _pendingSince = Environment.TickCount64;
            }
            else if (Environment.TickCount64 - _pendingSince >= 3000)
            {
                _placedEnd = wanted;
                _pendingEnd = -1;
            }
            return _placedEnd;
        }

        public IntPtr ControlHandle => _control.Handle;

        public Renderer(RenderHost host)
        {
            _host = host;
            _control = new ControlWindow(this);
            _overlay = LayeredWindow.CreateOverlay();
            _overlay.Dropped += OnOverlayDropped;
            _lightTaskbar = ReadLightTaskbar();
            _timer = new System.Windows.Forms.Timer { Interval = 1000 };
            _timer.Tick += (_, _) => SafeRefresh(periodic: true);
#if DEBUG
            // Debug builds only: simulate a hang to test the watchdog.
            if (Environment.GetEnvironmentVariable("VOICEBAR_DEBUG_HANG") == "1")
                _timer.Tick += (_, _) => { if (_tick == 5) Thread.Sleep(60000); };
#endif
            _timer.Start();
            SafeRefresh(periodic: false);
        }

        public void SafeRefresh(bool periodic)
        {
            try
            {
                if (periodic && ++_tick % 10 == 0) _lightTaskbar = ReadLightTaskbar();
                if (periodic) CheckExclusiveFullScreen();
                RefreshTaskbar(periodic);
                RefreshOverlay();
            }
            catch (Exception ex)
            {
                Log.Error("Refresh", ex);
            }
        }

        private void RefreshTaskbar(bool periodic)
        {
            var options = _host._options;
            if (!options.TaskbarEnabled)
            {
                DetachTaskbar();
                return;
            }

            var taskbar = Native.FindWindowW("Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero)
            {
                DetachTaskbar(); // Explorer is restarting; try again on the next tick
                return;
            }

            if (_taskbarWindow == null || _taskbarWindow.Handle == IntPtr.Zero || taskbar != _taskbarParent)
            {
                DetachTaskbar();
                _taskbarWindow = LayeredWindow.CreateTaskbarChild(taskbar);
                _taskbarParent = taskbar;
                _taskbarKey = "";
            }

            Native.GetClientRect(taskbar, out var client);
            int dpi = (int)Native.GetDpiForWindow(taskbar);
            if (dpi <= 0) dpi = 96;

            int trayStart = -1;
            var tray = Native.FindWindowExW(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray != IntPtr.Zero && Native.GetWindowRect(tray, out var trayRect) && trayRect.Width > 0)
            {
                Native.MapWindowPoints(IntPtr.Zero, taskbar, ref trayRect, 2);
                trayStart = client.Height > client.Width ? trayRect.Top : trayRect.Left;
            }

            bool vertical = client.Height > client.Width;

            // The weather button, in the same coordinates as the other widgets.
            (int Start, int End)? weather = null;
            if (!vertical && _widgetsButton.Span is { } span && Native.GetWindowRect(taskbar, out var bar))
                weather = (span.Left - bar.Left, span.Right - bar.Left);

            if (options.TaskbarAnchor == TaskbarAnchor.Right)
            {
                int end = trayStart > 0 ? trayStart : (vertical ? client.Height : client.Width);
                var widgets = Native.OtherTaskbarWidgets(taskbar);
                if (widgets == null && _placedEnd >= 0 && _placedClient == (client.Width, client.Height))
                {
                    // Start menu or search is open: we cannot see the other widgets, so stay put.
                    trayStart = _placedEnd;
                }
                else
                {
                    var others = (widgets ?? []).Select(r => vertical ? (r.Top, r.Bottom) : (r.Left, r.Right));
                    if (weather is { } w) others = others.Append(w);
                    trayStart = Layout.SkipNeighbours(end, others);
                }
            }

            else
            {
                var widgets = Native.OtherTaskbarWidgets(taskbar);
                if (widgets != null) // null = Start menu or search is open: stay put
                {
                    var others = widgets.Select(r => vertical ? (r.Top, r.Bottom) : (r.Left, r.Right));
                    if (weather is { } w) others = others.Append(w);
                    _leftStart = Layout.SkipFromStart(0, others);
                }
            }

            trayStart = StableEnd(trayStart, (client.Width, client.Height));

            var indicators = _host._indicators;
            var color = _lightTaskbar ? Color.FromArgb(255, 28, 28, 28) : Color.White;
            int iconPx = Layout.Scale(options.TaskbarIconSize, dpi);
            var key = $"{indicators}|{iconPx}|{color.ToArgb()}|{client.Width}x{client.Height}|{trayStart}|{options.TaskbarAnchor}|{options.TaskbarOffset}|{_leftStart}";

            if (key != _taskbarKey)
            {
                using var bmp = IconPainter.Paint(indicators, iconPx, color, background: false);
                var pos = Layout.InTaskbar(new Size(client.Width, client.Height), trayStart, bmp.Size,
                    options.TaskbarAnchor, Layout.Scale(options.TaskbarOffset, dpi), _leftStart);
                _taskbarWindow.Update(bmp, pos, Native.HWND_TOP);
                _taskbarKey = key;
            }
            else if (periodic)
            {
                // Explorer redraws its own content; keep our small window on top of it.
                Native.SetWindowPos(_taskbarWindow.Handle, Native.HWND_TOP, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        private void DetachTaskbar()
        {
            if (_taskbarWindow != null)
            {
                _taskbarWindow.DestroyHandle();
                _taskbarWindow = null;
            }
            _taskbarParent = IntPtr.Zero;
        }

        private void RefreshOverlay()
        {
            var options = _host._options;
            IntPtr monitor = IntPtr.Zero;

            if (options.OverlayEnabled)
            {
                if (options.OverlayPreview)
                    monitor = Native.MonitorFromPoint(new Native.POINT(), Native.MONITOR_DEFAULTTONEAREST);
                else
                    monitor = FullScreenMonitor();
            }

            // Drag-to-move only while the settings window shows the preview; otherwise clicks pass through.
            _overlay.Interactive = options.OverlayPreview;

            if (monitor == IntPtr.Zero)
            {
                if (_overlayVisible)
                {
                    Native.ShowWindow(_overlay.Handle, Native.SW_HIDE);
                    _overlayVisible = false;
                    _overlayKey = "";
                }
                return;
            }

            if (_overlay.IsDragging) return;

            var info = new Native.MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
            if (!Native.GetMonitorInfoW(monitor, ref info)) return;
            var m = info.Monitor;
            var rect = Rectangle.FromLTRB(m.Left, m.Top, m.Right, m.Bottom);
            _overlay.DragBounds = rect;
            int dpi = Native.MonitorDpi(monitor);
            int iconPx = Layout.Scale(options.OverlayIconSize, dpi);
            var indicators = _host._indicators;
            var key = $"{indicators}|{iconPx}|{rect}|{options.OverlayPosX:F4}|{options.OverlayPosY:F4}";

            if (key != _overlayKey || !_overlayVisible)
            {
                using var bmp = IconPainter.Paint(indicators, iconPx, Color.White, background: true);
                var pos = Layout.OnMonitor(rect, bmp.Size, options.OverlayPosX, options.OverlayPosY);
                _overlay.Update(bmp, pos, Native.HWND_TOPMOST);
                _overlayKey = key;
                _overlayVisible = true;
            }
            else
            {
                // Games often make themselves top-most too; stay above them without taking focus.
                Native.SetWindowPos(_overlay.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        private void OnOverlayDropped(Rectangle window)
        {
            var (fx, fy) = Layout.ToFractions(_overlay.DragBounds, window.Size, window.Location);
            _host.OverlayMoved?.Invoke(fx, fy);
        }

        private bool _exclusiveReported;

        /// <summary>Tells the app once per game session that the game uses exclusive full-screen.</summary>
        private void CheckExclusiveFullScreen()
        {
            if (!_host._options.OverlayEnabled) return;
            bool exclusive = Native.SHQueryUserNotificationState(out var state) == 0 &&
                             state == Native.QUNS_RUNNING_D3D_FULL_SCREEN;
            if (exclusive && !_exclusiveReported) _host.ExclusiveFullScreen?.Invoke();
            _exclusiveReported = exclusive;
        }

        /// <summary>Monitor of the foreground window if it is full-screen, otherwise zero.</summary>
        private IntPtr FullScreenMonitor()
        {
            var fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == _overlay.Handle) return IntPtr.Zero;

            var cls = Native.GetClassName(fg);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return IntPtr.Zero;

            if (!Native.GetWindowRect(fg, out var w)) return IntPtr.Zero;
            var monitor = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
            var info = new Native.MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
            if (!Native.GetMonitorInfoW(monitor, ref info)) return IntPtr.Zero;

            var m = info.Monitor;
            return Layout.CoversMonitor(Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom),
                                        Rectangle.FromLTRB(m.Left, m.Top, m.Right, m.Bottom)) ? monitor : IntPtr.Zero;
        }

        private static bool ReadLightTaskbar()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
                return key?.GetValue("SystemUsesLightTheme") is int v && v == 1;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            _timer.Dispose();
            _widgetsButton.Dispose();
            DetachTaskbar();
            _overlay.DestroyHandle();
            _control.DestroyHandle();
        }

        /// <summary>Message-only window: receives refresh requests and watchdog pings.</summary>
        private sealed class ControlWindow : NativeWindow
        {
            private readonly Renderer _renderer;

            public ControlWindow(Renderer renderer)
            {
                _renderer = renderer;
                CreateHandle(new CreateParams { Caption = "VoiceBar control", Parent = Native.HWND_MESSAGE });
            }

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case WM_REFRESH:
                        _renderer.SafeRefresh(periodic: false);
                        return;
                    case WM_QUIT_HOST:
                        Application.ExitThread();
                        return;
                }
                base.WndProc(ref m);
            }
        }
    }
}

/// <summary>A click-through window drawn from a bitmap with per-pixel transparency.</summary>
internal sealed class LayeredWindow : NativeWindow
{
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;

    private LayeredWindow(CreateParams cp) => CreateHandle(cp);

    /// <summary>Child of the taskbar. Clicks pass through to the taskbar.</summary>
    public static LayeredWindow CreateTaskbarChild(IntPtr taskbar) => new(new CreateParams
    {
        Caption = "VoiceBar",
        Parent = taskbar,
        Style = Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPSIBLINGS,
        ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_NOPARENTNOTIFY,
        Width = 1,
        Height = 1,
    });

    /// <summary>Top-most popup over full-screen apps. Never takes focus, clicks pass through.</summary>
    public static LayeredWindow CreateOverlay() => new(new CreateParams
    {
        Caption = "VoiceBar overlay",
        Style = Native.WS_POPUP,
        ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST |
                  Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
        Width = 1,
        Height = 1,
    });

    public void Update(Bitmap bitmap, Point position, IntPtr insertAfter)
    {
        if (Handle == IntPtr.Zero) return;

        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(memDc, hBitmap);
        try
        {
            var size = new Native.SIZE { Cx = bitmap.Width, Cy = bitmap.Height };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.SetWindowPos(Handle, insertAfter, position.X, position.Y, bitmap.Width, bitmap.Height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
            Native.UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBitmap);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // ---- drag to move (overlay preview only) ----

    private const int WM_SETCURSOR = 0x0020;
    private const int WM_MOVING = 0x0216;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private const int HTCAPTION = 2;

    private bool _interactive;

    /// <summary>Area the window may be dragged in (its monitor).</summary>
    public Rectangle DragBounds { get; set; }

    public bool IsDragging { get; private set; }

    /// <summary>Raised with the window rectangle when the user lets go after dragging.</summary>
    public event Action<Rectangle>? Dropped;

    /// <summary>When true the window can be dragged with the mouse; when false clicks pass through.</summary>
    public bool Interactive
    {
        get => _interactive;
        set
        {
            if (_interactive == value || Handle == IntPtr.Zero) return;
            _interactive = value;
            long ex = Native.GetWindowLongPtrW(Handle, Native.GWL_EXSTYLE).ToInt64();
            ex = value ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
            Native.SetWindowLongPtrW(Handle, Native.GWL_EXSTYLE, new IntPtr(ex));
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_NCHITTEST:
                // In drag mode the whole icon acts like a title bar, so Windows moves it for us.
                m.Result = _interactive ? HTCAPTION : HTTRANSPARENT;
                return;
            case WM_MOUSEACTIVATE:
                m.Result = MA_NOACTIVATE;
                return;
            case WM_SETCURSOR when _interactive:
                Native.SetCursor(Native.LoadCursorW(IntPtr.Zero, Native.IDC_SIZEALL));
                m.Result = 1;
                return;
            case WM_ENTERSIZEMOVE:
                IsDragging = true;
                break;
            case WM_MOVING when !DragBounds.IsEmpty:
            {
                var r = System.Runtime.InteropServices.Marshal.PtrToStructure<Native.RECT>(m.LParam);
                var kept = Layout.KeepInside(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), DragBounds);
                r = new Native.RECT { Left = kept.Left, Top = kept.Top, Right = kept.Right, Bottom = kept.Bottom };
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
                m.Result = 1;
                return;
            }
            case WM_EXITSIZEMOVE:
                IsDragging = false;
                if (Native.GetWindowRect(Handle, out var w))
                    Dropped?.Invoke(Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom));
                break;
        }
        base.WndProc(ref m);
    }
}
