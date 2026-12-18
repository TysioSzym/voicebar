# Security

## What VoiceBar does and does not do

- Runs as the current user. It never asks for administrator rights (`asInvoker` manifest).
- Talks to Discord only through Discord's own local IPC pipe (`\\.\pipe\discord-ipc-N`).
  It **only reads** voice settings and voice state. It cannot change anything in Discord,
  and never reads messages.
- The only internet connection is to `https://discord.com/api/.../oauth2/token`, to get or
  refresh the sign-in token. No telemetry, no analytics, no update checks.
- Does not inject code into Explorer, Discord or games. The taskbar icons are VoiceBar's own
  small window; Windows draws it inside the taskbar.
- Writes only:
  - `%APPDATA%\VoiceBar\` – settings and a small error log (no secrets in the log),
  - `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\VoiceBar` – only while
    "Start with Windows" is on.
- Reads (never writes) `HKCU\...\CapabilityAccessManager\ConsentStore\webcam` to see whether
  Discord is using the camera.
- The Discord token and optional Client Secret are encrypted with Windows DPAPI, so only your
  Windows account on this PC can read them.
- No third-party libraries. Only .NET and Windows APIs.

## Safety net

A watchdog checks every second that VoiceBar still responds. If the drawing thread hangs for a
few seconds, VoiceBar turns the taskbar widget off (safe mode) and closes itself, so it can never
keep the taskbar frozen. You can always close it from the tray icon or Task Manager
(`VoiceBar.exe`).

## Reporting a vulnerability

Please use GitHub's **Report a vulnerability** button (Security tab → Advisories) instead of a
public issue.
