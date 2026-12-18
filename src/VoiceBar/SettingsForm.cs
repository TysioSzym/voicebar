using System.Diagnostics;
using System.Drawing;

namespace VoiceBar;

/// <summary>Settings window. Changes are previewed live and saved only with "Save".</summary>
internal sealed class SettingsForm : Form
{
    private const string PortalUrl = "https://discord.com/developers/applications";

    private readonly Settings _settings;
    private readonly Action<DisplayOptions> _preview;

    private readonly TextBox _clientId = new() { Width = 220 };
    private readonly TextBox _clientSecret = new() { Width = 220, UseSystemPasswordChar = true };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(420, 0) };

    private readonly CheckBox _taskbarEnabled = new() { Text = Strings.ShowOnTaskbar, AutoSize = true };
    private readonly ComboBox _side = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly NumericUpDown _taskbarOffset = Number(0, 4000);
    private readonly NumericUpDown _taskbarSize = Number(10, 48);

    private readonly CheckBox _overlayEnabled = new() { Text = Strings.ShowOverlay, AutoSize = true };
    private readonly NumericUpDown _overlaySize = Number(10, 128);
    private double _overlayX, _overlayY;

    private readonly CheckBox _autostart = new() { Text = Strings.Autostart, AutoSize = true };

    /// <summary>User pressed Connect: (client id, client secret or null to keep the saved one).</summary>
    public event Action<string, string?>? ConnectRequested;

    public SettingsForm(Settings settings, DiscordStatus status, Action<DisplayOptions> preview)
    {
        _settings = settings.Clone();
        _preview = preview;

        Text = "VoiceBar – " + Strings.Settings;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        Padding = new Padding(12);
        ShowInTaskbar = true;

        _side.Items.AddRange([Strings.Right, Strings.Left]);

        // Discord
        var connect = new Button { Text = Strings.Connect, AutoSize = true };
        connect.Click += (_, _) =>
        {
            var secret = _clientSecret.Text.Trim();
            ConnectRequested?.Invoke(_clientId.Text.Trim(), secret.Length > 0 ? secret : null);
            _clientSecret.Text = "";
            _clientSecret.PlaceholderText = secret.Length > 0 || _settings.ClientSecretProtected != null ? "••••••••" : "";
        };
        var help = new LinkLabel { Text = Strings.SetupHelp + " (Discord Developer Portal)", AutoSize = true };
        help.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(PortalUrl) { UseShellExecute = true });

        var discord = Group(Strings.DiscordGroup,
            Row(Strings.ClientId, _clientId),
            Row(Strings.ClientSecret, _clientSecret),
            Row("", Flow(connect, _status)),
            Row("", help));

        var taskbar = Group(Strings.TaskbarGroup,
            Row("", _taskbarEnabled),
            Row(Strings.Side, _side),
            Row(Strings.Distance, _taskbarOffset),
            Row(Strings.IconSize, _taskbarSize));

        var resetPosition = new Button { Text = Strings.ResetPosition, AutoSize = true };
        resetPosition.Click += (_, _) =>
        {
            var defaults = new Settings();
            SetOverlayPosition(defaults.OverlayPosX, defaults.OverlayPosY);
        };

        var overlay = Group(Strings.OverlayGroup,
            Row("", _overlayEnabled),
            Row(Strings.IconSize, _overlaySize),
            Row(Strings.Position, resetPosition),
            Row("", new Label { Text = Strings.DragHint, AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText }),
            Row("", new Label { Text = Strings.ExclusiveHint, AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = SystemColors.GrayText }));

        var save = new Button { Text = Strings.Save, AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Strings.Cancel, AutoSize = true, DialogResult = DialogResult.Cancel };
        AcceptButton = save;
        CancelButton = cancel;
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, save]);

        var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        root.Controls.Add(discord);
        root.Controls.Add(taskbar);
        root.Controls.Add(overlay);
        root.Controls.Add(_autostart);
        root.Controls.Add(buttons);
        Controls.Add(root);

        LoadValues();
        UpdateStatus(status);

        foreach (var c in new Control[] { _taskbarEnabled, _side, _taskbarOffset, _taskbarSize, _overlayEnabled, _overlaySize })
        {
            switch (c)
            {
                case CheckBox cb: cb.CheckedChanged += (_, _) => Preview(); break;
                case ComboBox co: co.SelectedIndexChanged += (_, _) => Preview(); break;
                case NumericUpDown n: n.ValueChanged += (_, _) => Preview(); break;
            }
        }
        Shown += (_, _) => Preview();
    }

    /// <summary>The edited settings (valid after the dialog returns OK).</summary>
    public Settings Result
    {
        get
        {
            ReadValues();
            return _settings;
        }
    }

    /// <summary>Called when the user drags the overlay preview.</summary>
    public void SetOverlayPosition(double fx, double fy)
    {
        _overlayX = fx;
        _overlayY = fy;
        Preview();
    }

    public void UpdateStatus(DiscordStatus status)
    {
        _status.Text = Strings.Status(status);
        _status.ForeColor = status.State == ConnectionState.Connected ? Color.SeaGreen
                          : status.State == ConnectionState.Error ? Color.Firebrick : SystemColors.ControlText;
    }

    private void LoadValues()
    {
        _clientId.Text = _settings.ClientId;
        _clientSecret.PlaceholderText = _settings.ClientSecretProtected != null ? "••••••••" : "";
        _taskbarEnabled.Checked = _settings.TaskbarEnabled;
        _side.SelectedIndex = _settings.TaskbarAnchor == TaskbarAnchor.Right ? 0 : 1;
        _taskbarOffset.Value = _settings.TaskbarOffset;
        _taskbarSize.Value = _settings.TaskbarIconSize;
        _overlayEnabled.Checked = _settings.OverlayEnabled;
        _overlayX = _settings.OverlayPosX;
        _overlayY = _settings.OverlayPosY;
        _overlaySize.Value = _settings.OverlayIconSize;
        _autostart.Checked = _settings.Autostart;
    }

    private void ReadValues()
    {
        _settings.ClientId = _clientId.Text.Trim();
        var secret = _clientSecret.Text.Trim();
        if (secret.Length > 0) _settings.ClientSecret = secret;
        _settings.TaskbarEnabled = _taskbarEnabled.Checked;
        _settings.TaskbarAnchor = _side.SelectedIndex == 1 ? TaskbarAnchor.Left : TaskbarAnchor.Right;
        _settings.TaskbarOffset = (int)_taskbarOffset.Value;
        _settings.TaskbarIconSize = (int)_taskbarSize.Value;
        _settings.OverlayEnabled = _overlayEnabled.Checked;
        _settings.OverlayPosX = _overlayX;
        _settings.OverlayPosY = _overlayY;
        _settings.OverlayIconSize = (int)_overlaySize.Value;
        _settings.Autostart = _autostart.Checked;
        _settings.Normalize();
    }

    private void Preview()
    {
        ReadValues();
        _preview(DisplayOptions.From(_settings, preview: true));
    }

    // ---- layout helpers ----

    private static NumericUpDown Number(int min, int max) => new() { Minimum = min, Maximum = max, Width = 90 };

    private static (string Label, Control Control) Row(string label, Control control) => (label, control);

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        panel.Controls.AddRange(controls);
        foreach (Control c in controls) c.Anchor = AnchorStyles.Left;
        return panel;
    }

    private static GroupBox Group(string title, params (string Label, Control Control)[] rows)
    {
        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (var (label, control) in rows)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            control.Anchor = AnchorStyles.Left;
            table.Controls.Add(control);
        }
        var group = new GroupBox { Text = title, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8) };
        group.Controls.Add(table);
        return group;
    }
}
