using Microsoft.Win32;

namespace VoiceBar;

/// <summary>
/// Asks Windows whether Discord is using the camera right now.
/// Windows records camera use per app in the registry (the same data behind the camera icon
/// in the system tray). We only read it; nothing is written.
/// </summary>
internal static class CameraDetector
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam\NonPackaged";

    public static bool IsDiscordUsingCamera()
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
            if (root == null) return false;

            foreach (var name in root.GetSubKeyNames())
            {
                // Sub key names are exe paths with '#' instead of '\', e.g. C:#Users#...#Discord.exe
                var exe = name[(name.LastIndexOf('#') + 1)..];
                if (!exe.StartsWith("Discord", StringComparison.OrdinalIgnoreCase)) continue;

                using var app = root.OpenSubKey(name, writable: false);
                if (app?.GetValue("LastUsedTimeStop") is long stop && stop == 0 &&
                    app.GetValue("LastUsedTimeStart") is long start && start != 0)
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Camera check", ex);
        }
        return false;
    }
}
