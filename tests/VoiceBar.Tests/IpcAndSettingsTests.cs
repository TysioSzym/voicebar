using System.Text.Json;
using Xunit;

namespace VoiceBar.Tests;

public class IpcFrameTests
{
    [Fact]
    public async Task Encode_then_read_round_trips()
    {
        var bytes = IpcFrame.Encode(IpcFrame.Frame, "{\"cmd\":\"ZAŻÓŁĆ\"}");
        using var stream = new MemoryStream(bytes);
        var (op, json) = await IpcFrame.ReadAsync(stream, CancellationToken.None);
        Assert.Equal(IpcFrame.Frame, op);
        Assert.Equal("{\"cmd\":\"ZAŻÓŁĆ\"}", json);
    }

    [Fact]
    public async Task Rejects_oversized_frame()
    {
        var header = new byte[8];
        BitConverter.GetBytes(IpcFrame.Frame).CopyTo(header, 0);
        BitConverter.GetBytes(IpcFrame.MaxPayload + 1).CopyTo(header, 4);
        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFrame.ReadAsync(stream, CancellationToken.None));
    }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_are_safe()
    {
        var s = new Settings();
        Assert.True(s.Autostart);
        Assert.True(s.TaskbarEnabled);
        Assert.True(s.OverlayEnabled);
        Assert.Null(s.AccessTokenProtected);
    }

    [Fact]
    public void Normalize_clamps_hand_edited_values()
    {
        var s = new Settings { ClientId = " 12ab34 ", TaskbarIconSize = 9999, OverlayPosX = -5, OverlayPosY = double.NaN, TaskbarAnchor = (TaskbarAnchor)42 };
        s.Normalize();
        Assert.Equal("1234", s.ClientId);
        Assert.Equal(48, s.TaskbarIconSize);
        Assert.Equal(0, s.OverlayPosX);
        Assert.Equal(0.025, s.OverlayPosY);
        Assert.Equal(TaskbarAnchor.Right, s.TaskbarAnchor);
    }

    [Fact]
    public void Old_settings_get_smaller_overlay_and_new_position()
    {
        // 0.1.0 file: no SettingsVersion, corner fields, 24 px overlay.
        var json = """{ "ClientId": "1", "OverlayIconSize": 24, "OverlayCorner": "BottomLeft", "OverlayOffsetX": 50 }""";
        var s = JsonSerializer.Deserialize(json, SettingsJson.Default.Settings)!;
        Assert.Equal(1, s.SettingsVersion);
        s.Migrate();
        Assert.Equal(16, s.OverlayIconSize);
        Assert.Equal(2, s.SettingsVersion);
    }

    [Fact]
    public void New_settings_default_to_small_overlay() => Assert.Equal(16, new Settings().OverlayIconSize);

    [Fact]
    public void Secrets_are_encrypted_and_not_in_json()
    {
        var s = new Settings { ClientSecret = "super-secret-value", AccessToken = "token-value" };
        var json = JsonSerializer.Serialize(s, SettingsJson.Default.Settings);
        Assert.DoesNotContain("super-secret-value", json);
        Assert.DoesNotContain("token-value", json);

        var copy = s.Clone();
        Assert.Equal("super-secret-value", copy.ClientSecret);
        Assert.Equal("token-value", copy.AccessToken);
    }
}
