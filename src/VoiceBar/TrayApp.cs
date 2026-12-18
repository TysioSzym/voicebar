using System.Drawing;

namespace VoiceBar;

/// <summary>Main thread: tray icon, settings, and glue between Discord and the display.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly SynchronizationContext _ui;
    private Settings _settings;
    private readonly DiscordClient _discord = new();
    private readonly RenderHost _render;
    private readonly Watchdog _watchdog;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer;
    private SettingsForm? _settingsForm;
    private DiscordStatus _status = new(ConnectionState.NotConfigured);
    private bool _cameraInUse;
    private Indicators? _shown;

    public TrayApp()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settings = Settings.Load();

        bool safeMode = _settings.SafeModeTriggered;
        if (safeMode)
        {
            _settings.SafeModeTriggered = false;
            TrySave();
        }

        Autostart.Apply(_settings.Autostart);

        _render = new RenderHost(DisplayOptions.From(_settings));
        _render.OverlayMoved += (fx, fy) => _ui.Post(_ => _settingsForm?.SetOverlayPosition(fx, fy), null);
        _render.ExclusiveFullScreen += () => _ui.Post(_ => OnExclusiveFullScreen(), null);
        _render.Start();

        _watchdog = new Watchdog(() => _render.ControlHandle);
        _watchdog.Start();

        var menu = new ContextMenuStrip();
        menu.Items.Add(Strings.Settings, null, (_, _) => ShowSettings());
        menu.Items.Add(Strings.Reconnect, null, (_, _) => StartDiscord(authorize: false));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Strings.Uninstall, null, (_, _) => Uninstall());
        menu.Items.Add(Strings.Exit, null, (_, _) => ExitThread());

        _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true, Text = "VoiceBar" };
        _tray.DoubleClick += (_, _) => ShowSettings();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_status.MissingPermissions) StartDiscord(authorize: true);
        };

        _discord.StatusChanged += s => _ui.Post(_ => OnStatus(s), null);
        _discord.TokensChanged += t => _ui.Post(_ => OnTokens(t), null);

        _timer = new System.Windows.Forms.Timer { Interval = 1000 };
        _timer.Tick += (_, _) => OnTick();
        _timer.Start();

        UpdateDisplay();
        StartDiscord(authorize: false);

        if (safeMode)
            _tray.ShowBalloonTip(10000, "VoiceBar", Strings.SafeMode, ToolTipIcon.Warning);
        else if (string.IsNullOrEmpty(_settings.ClientId))
            _ui.Post(_ => ShowSettings(), null); // first run
    }

    private void StartDiscord(bool authorize)
    {
        _discord.Start(new Credentials(_settings.ClientId, _settings.ClientSecret, _settings.AccessToken,
            _settings.RefreshToken, _settings.TokenExpiresUtc), authorize);
    }

    private int _ticks;

    private void OnTick()
    {
        _watchdog.UiHeartbeat();
        // Camera check every 2 s, only while connected to Discord.
        if (++_ticks % 2 == 0)
        {
            bool camera = _status.State == ConnectionState.Connected && CameraDetector.IsDiscordUsingCamera();
            if (camera != _cameraInUse)
            {
                Log.Info($"Windows camera record for Discord: {(camera ? "in use" : "not in use")}");
                _cameraInUse = camera;
                UpdateDisplay();
            }
        }
    }

    private DateTime _lastExclusiveNotice = DateTime.MinValue;

    /// <summary>Explains once (at most every 6 hours) why the overlay cannot appear in this game.</summary>
    private void OnExclusiveFullScreen()
    {
        if (DateTime.UtcNow - _lastExclusiveNotice < TimeSpan.FromHours(6)) return;
        _lastExclusiveNotice = DateTime.UtcNow;
        _tray.ShowBalloonTip(15000, "VoiceBar", Strings.ExclusiveNotice, ToolTipIcon.Info);
    }

    private void OnStatus(DiscordStatus status)
    {
        _status = status;
        _settingsForm?.UpdateStatus(status);
        UpdateDisplay();

        // After an update that needs new Discord permissions: ask once, the user clicks to approve.
        if (status.MissingPermissions && !_permissionsAsked)
        {
            _permissionsAsked = true;
            _tray.ShowBalloonTip(20000, "VoiceBar", Strings.NeedPermissions, ToolTipIcon.Info);
        }
    }

    private bool _permissionsAsked;

    private void OnTokens(TokenSet tokens)
    {
        _settings.AccessToken = tokens.AccessToken;
        if (tokens.RefreshToken != null) _settings.RefreshToken = tokens.RefreshToken;
        _settings.TokenExpiresUtc = tokens.ExpiresUtc;
        TrySave();
    }

    private void UpdateDisplay()
    {
        bool connected = _status.State == ConnectionState.Connected;
        var indicators = new Indicators(
            Connected: connected,
            Muted: connected && _status.Muted,
            Deafened: connected && _status.Deafened,
            // Discord's voice state when it reports the camera, otherwise Windows' camera-usage record.
            Camera: connected && _status.InVoiceChannel && (_status.Video == true || _cameraInUse),
            Screen: connected && _status.InVoiceChannel && _status.Stream == true);

        _render.Show(indicators);

        var tooltip = Strings.Tooltip(indicators, _status);
        _tray.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;

        if (indicators != _shown)
        {
            var old = _tray.Icon;
            _tray.Icon = IconPainter.TrayIcon(indicators, SystemInformation.SmallIconSize.Width * 2, Color.White);
            old?.Dispose();
            _shown = indicators;
        }
    }

    private void ShowSettings()
    {
        if (_settingsForm != null)
        {
            _settingsForm.Activate();
            return;
        }

        _settingsForm = new SettingsForm(_settings, _status, options => _render.Apply(options));
        _settingsForm.ConnectRequested += (id, secret) =>
        {
            _settings.ClearTokens(); // "Connect" always asks Discord again (new permissions after an update)
            _settings.ClientId = id;
            if (secret != null) _settings.ClientSecret = secret;
            _settings.Normalize();
            TrySave();
            StartDiscord(authorize: true);
        };

        if (_settingsForm.ShowDialog() == DialogResult.OK)
        {
            var updated = _settingsForm.Result;
            bool credentialsChanged = updated.ClientId != _settings.ClientId || updated.ClientSecretProtected != _settings.ClientSecretProtected;
            // Tokens may have changed while the window was open; keep the newest ones.
            updated.AccessTokenProtected = _settings.AccessTokenProtected;
            updated.RefreshTokenProtected = _settings.RefreshTokenProtected;
            updated.TokenExpiresUtc = _settings.TokenExpiresUtc;
            if (updated.ClientId != _settings.ClientId) updated.ClearTokens();

            _settings = updated;
            TrySave();
            Autostart.Apply(_settings.Autostart);
            if (credentialsChanged) StartDiscord(authorize: false);
        }

        _render.Apply(DisplayOptions.From(_settings));
        _settingsForm.Dispose();
        _settingsForm = null;
    }

    private void Uninstall()
    {
        if (MessageBox.Show(Strings.UninstallConfirm, "VoiceBar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        Autostart.Apply(false);
        _discord.Dispose();
        try
        {
            if (Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, recursive: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "VoiceBar", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        _uninstalled = true;
        ExitThread();
    }

    private bool _uninstalled;

    private void TrySave()
    {
        if (_uninstalled) return;
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            Log.Error("Saving settings", ex);
        }
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _watchdog.Dispose();
        _discord.Dispose();
        _render.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        base.ExitThreadCore();
    }
}
