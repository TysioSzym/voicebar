# VoiceBar

Small, open-source Windows 11 app that shows your **Discord** voice status on the taskbar:

| Icon | When |
|---|---|
| 🎤 microphone (white) | always visible: you are not muted |
| 🎤 crossed-out microphone (red) | you are muted or deafened |
| 🎧 crossed-out headphones (red) | your sound is off (deafened) |
| 🎤 grey microphone | not connected to Discord |
| 📷 camera | only while your camera is on |
| 🖥️ screen | only while you share your screen (Go Live) |

When a game or video runs full-screen, the taskbar is hidden, so VoiceBar shows the same icons in a
corner of the screen instead (drag it where you want, change its size, or turn it off).

> VoiceBar is not affiliated with or endorsed by Discord Inc.

## Why it is safe and light

- One small `.exe`, no installer, no administrator rights, no services, no drivers.
- **Read-only** access to Discord through Discord's official local RPC interface. It never
  changes anything in Discord and never reads messages.
- No code injection into Explorer, Discord or games (anti-cheat friendly). The overlay is a normal
  click-through window that never takes focus.
- Built-in watchdog: if VoiceBar ever stops responding (for example after a Windows update), it
  turns the taskbar widget off and closes itself, so the taskbar can never stay frozen.
- Your Discord token is encrypted with Windows DPAPI (only your Windows account can read it).
- No telemetry. The only internet connection is to `discord.com` to sign in.

Details: [SECURITY.md](SECURITY.md).

## Requirements

- Windows 11 (Windows 10 is **not tested yet** – it may work, feedback welcome in Issues)
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- Discord desktop app

## Setup (about 3 minutes, once)

Discord only lets an app read your voice status if **you** created that app in the Discord
Developer Portal. That is why every user makes their own (free) Discord application.

1. Open <https://discord.com/developers/applications> and sign in with your Discord account.
2. **New Application** → any name, e.g. `VoiceBar` → accept the terms → **Create**.
3. Copy the **Application ID** (General Information page).
4. Go to **OAuth2**:
   - under **Redirects** add `http://localhost` and press **Save Changes**,
   - turn on **Public Client** and save (then no Client Secret is needed).
5. Start `VoiceBar.exe`, paste the Application ID in Settings and press **Connect**.
6. Discord shows an **Authorize** window – accept it. Done.

If your app is not a Public Client, press **Reset Secret** on the OAuth2 page and paste the secret
into the optional *Client Secret* field. It is stored encrypted.

See also [docs/discord-setup.md](docs/discord-setup.md).

## Using it

- Right-click the VoiceBar icon in the notification area (system tray) for **Settings** and **Exit**.
  On Windows 11 the icon may be hidden under the `^` arrow; you can drag it onto the taskbar.
- **Settings**: taskbar side, distance and icon size; overlay size and position (drag the preview
  with the mouse); start with
  Windows (on by default). While the Settings window is open you see a live preview.
- If the icons cover something on your taskbar, change the *Distance* or *Side*.

## Uninstall

Tray icon → **Uninstall…** removes the autostart entry, settings and saved sign-in, then closes the
app. Delete `VoiceBar.exe` afterwards. Optionally remove the app in Discord:
*User Settings → Authorized Apps*.

Manual way: delete `%APPDATA%\VoiceBar` and the `VoiceBar` value in
`HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`.

## Known limitations

- Windows 10 is untested. On its taskbar the app buttons reach the clock, so with many open
  windows the icons may cover the last button; change *Distance* or *Side* in Settings.
- Windows 11 has no official API for taskbar widgets. VoiceBar places its own small window inside the
  taskbar (no injection). A future Windows update could break this; the watchdog then turns it off
  and the tray icon keeps working.
- Exclusive full-screen games (mostly older DirectX 9 titles) do not allow any overlay on top.
  Borderless/windowed full-screen works.
  In CS2 pick *Settings → Video → Display mode → Fullscreen windowed*.
- Discord's RPC interface is limited to apps you own (or up to 50 testers you invite).
- The camera icon uses Discord's voice state when available, otherwise Windows' camera-usage
  record for Discord.

## Build from source

```powershell
dotnet test tests/VoiceBar.Tests
dotnet publish src/VoiceBar -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

## License

[MIT](LICENSE)
