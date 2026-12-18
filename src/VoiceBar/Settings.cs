using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceBar;

public enum TaskbarAnchor { Right, Left }

/// <summary>User settings, stored as JSON in %APPDATA%\VoiceBar\settings.json.</summary>
public sealed class Settings
{
    // Discord
    public string ClientId { get; set; } = "";
    /// <summary>Optional. Encrypted with Windows DPAPI (current user only).</summary>
    public string? ClientSecretProtected { get; set; }
    public string? AccessTokenProtected { get; set; }
    public string? RefreshTokenProtected { get; set; }
    public DateTime TokenExpiresUtc { get; set; }

    // Taskbar widget
    public bool TaskbarEnabled { get; set; } = true;
    public TaskbarAnchor TaskbarAnchor { get; set; } = TaskbarAnchor.Right;
    public int TaskbarOffset { get; set; } = 8;
    public int TaskbarIconSize { get; set; } = 16;

    // Overlay shown over full-screen apps (games).
    // Position as a fraction of the free space on the monitor: 0 = left/top edge, 1 = right/bottom edge.
    // Fractions keep the place when a game changes the screen resolution.
    public bool OverlayEnabled { get; set; } = true;
    public double OverlayPosX { get; set; } = 0.985;
    public double OverlayPosY { get; set; } = 0.025;
    public int OverlayIconSize { get; set; } = 16;

    /// <summary>Files from 0.1.0 have no version field and read as 1.</summary>
    public int SettingsVersion { get; set; } = 1;
    private const int CurrentVersion = 2;

    public bool Autostart { get; set; } = true;

    /// <summary>Set by the watchdog when the taskbar widget stopped responding.</summary>
    public bool SafeModeTriggered { get; set; }

    [JsonIgnore]
    public string? ClientSecret
    {
        get => Reveal(ClientSecretProtected);
        set => ClientSecretProtected = Hide(value);
    }

    [JsonIgnore]
    public string? AccessToken
    {
        get => Reveal(AccessTokenProtected);
        set => AccessTokenProtected = Hide(value);
    }

    [JsonIgnore]
    public string? RefreshToken
    {
        get => Reveal(RefreshTokenProtected);
        set => RefreshTokenProtected = Hide(value);
    }

    public void ClearTokens()
    {
        AccessTokenProtected = null;
        RefreshTokenProtected = null;
        TokenExpiresUtc = default;
    }

    /// <summary>Keeps numbers in sane ranges (protects against a hand-edited file).</summary>
    public void Normalize()
    {
        ClientId = new string((ClientId ?? "").Where(char.IsDigit).Take(32).ToArray());
        TaskbarOffset = Math.Clamp(TaskbarOffset, 0, 4000);
        TaskbarIconSize = Math.Clamp(TaskbarIconSize, 10, 48);
        OverlayPosX = double.IsFinite(OverlayPosX) ? Math.Clamp(OverlayPosX, 0, 1) : 0.985;
        OverlayPosY = double.IsFinite(OverlayPosY) ? Math.Clamp(OverlayPosY, 0, 1) : 0.025;
        OverlayIconSize = Math.Clamp(OverlayIconSize, 10, 128);
        if (!Enum.IsDefined(TaskbarAnchor)) TaskbarAnchor = TaskbarAnchor.Right;
    }

    /// <summary>Upgrades settings saved by an older version.</summary>
    internal void Migrate()
    {
        if (SettingsVersion < 2)
        {
            // 0.1.0 used corners and a 24 px default; the overlay is now dragged and smaller by default.
            if (OverlayIconSize == 24) OverlayIconSize = 16;
            OverlayPosX = 0.985;
            OverlayPosY = 0.025;
        }
        SettingsVersion = CurrentVersion;
    }

    public Settings Clone()
    {
        var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(this, SettingsJson.Default.Settings), SettingsJson.Default.Settings)!;
        return copy;
    }

    // ---- storage ----

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoiceBar");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.Settings);
                if (s != null)
                {
                    s.Migrate();
                    s.Normalize();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Settings could not be read, using defaults", ex);
        }
        return new Settings();
    }

    public void Save()
    {
        Normalize();
        SettingsVersion = CurrentVersion;
        Directory.CreateDirectory(Folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        File.Move(tmp, FilePath, overwrite: true);
    }

    private static string? Hide(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        return Convert.ToBase64String(Native.Protect(Encoding.UTF8.GetBytes(plain)));
    }

    private static string? Reveal(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try
        {
            return Encoding.UTF8.GetString(Native.Unprotect(Convert.FromBase64String(protectedValue)));
        }
        catch
        {
            return null; // e.g. file copied from another user or PC
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsJson : JsonSerializerContext { }
