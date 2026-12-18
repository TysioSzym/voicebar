using System.Diagnostics;

namespace VoiceBar;

/// <summary>
/// Safety net. Every second it checks that the drawing thread and the main thread still respond.
/// If either hangs, it turns the taskbar widget off in the settings (safe mode) and ends the
/// process, so a problem in VoiceBar can never keep the Windows taskbar frozen.
/// </summary>
internal sealed class Watchdog : IDisposable
{
    private const int RenderTimeoutMs = 2000;   // per ping
    private const int RenderMaxFailures = 3;    // ~6-9 s without an answer
    private const long UiMaxSilenceMs = 20000;  // main thread (tray menu, settings window)

    private readonly Func<IntPtr> _renderHandle;
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _uiHeartbeat = Environment.TickCount64;

    public Watchdog(Func<IntPtr> renderHandle)
    {
        _renderHandle = renderHandle;
        _thread = new Thread(Run) { IsBackground = true, Name = "VoiceBar watchdog", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    /// <summary>Called by a timer on the main thread.</summary>
    public void UiHeartbeat() => Interlocked.Exchange(ref _uiHeartbeat, Environment.TickCount64);

    public void Dispose() => _stop = true;

    private void Run()
    {
        int failures = 0;
        long last = Environment.TickCount64;

        while (!_stop)
        {
            Thread.Sleep(1000);
            long now = Environment.TickCount64;

            // After sleep/hibernate the clock jumps: start counting again.
            if (now - last > 10000)
            {
                failures = 0;
                UiHeartbeat();
            }
            last = now;

            var handle = _renderHandle();
            if (handle != IntPtr.Zero)
            {
                var ok = Native.SendMessageTimeoutW(handle, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero,
                    Native.SMTO_ABORTIFHUNG | Native.SMTO_BLOCK, RenderTimeoutMs, out _);
                failures = ok == IntPtr.Zero && Native.IsWindow(handle) ? failures + 1 : 0;
                if (failures >= RenderMaxFailures)
                    Trip("drawing thread stopped responding");
            }

            if (Environment.TickCount64 - Interlocked.Read(ref _uiHeartbeat) > UiMaxSilenceMs)
                Trip("main thread stopped responding");
        }
    }

    private static void Trip(string reason)
    {
        try
        {
            Log.Error($"Watchdog: {reason}. Taskbar widget disabled (safe mode), closing.");
            var settings = Settings.Load();
            settings.TaskbarEnabled = false;
            settings.SafeModeTriggered = true;
            settings.Save();
        }
        catch
        {
            // Closing is more important than saving.
        }
        // Ends the process immediately; Windows removes our window from the taskbar.
        Process.GetCurrentProcess().Kill();
    }
}
