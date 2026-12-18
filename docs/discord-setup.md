# Discord setup – why and how

## Why do I need my own Discord application?

VoiceBar reads your mute / camera / screen-share state through Discord's local RPC interface.
Discord allows this only for applications it has approved, or for the owner (and up to 50 invited
testers) of an application. VoiceBar is open source, so it cannot ship a shared secret, and using
someone else's application ID would break Discord's rules. Creating your own application is free
and takes a few minutes.

## What VoiceBar asks Discord for

Scopes `rpc`, `rpc.voice.read`, `rpc.video.read` and `rpc.screenshare.read`. VoiceBar only uses read commands:
`GET_VOICE_SETTINGS`, `GET_SELECTED_VOICE_CHANNEL`, `GET_CHANNEL` and subscriptions to
`VOICE_SETTINGS_UPDATE`, `VOICE_CHANNEL_SELECT`, `VOICE_STATE_*`,
`VIDEO_STATE_UPDATE`, `SCREENSHARE_STATE_UPDATE`.

Sign-in uses OAuth2 with PKCE. The access and refresh tokens are encrypted with Windows DPAPI in
`%APPDATA%\VoiceBar\settings.json`.

## Steps

1. <https://discord.com/developers/applications> → **New Application** → name it (e.g. `VoiceBar`).
2. **General Information** → copy **Application ID**.
3. **OAuth2** → **Redirects** → add `http://localhost` → **Save Changes**.
4. **OAuth2** → turn on **Public Client** → **Save Changes**.
5. VoiceBar → Settings → paste the Application ID → **Connect** → accept in Discord.

## Troubleshooting

| Status | What to do |
|---|---|
| Discord is not running | Start the Discord desktop app (not the browser version). |
| Discord: Invalid Client ID | Check the Application ID. |
| Token error: invalid_client | Turn on Public Client, or enter the Client Secret. |
| Token error about redirect_uri | Add `http://localhost` under OAuth2 → Redirects. |
| Authorize window does not appear | Bring Discord to the front; it may be behind other windows. |

To revoke access: Discord → User Settings → Authorized Apps → remove your VoiceBar app.
