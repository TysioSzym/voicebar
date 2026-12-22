# Changelog

## 0.1.5 – 2026-12-22

- Fix: with the icons on the left side of the taskbar, they no longer cover the Windows weather
  (widgets) button.

## 0.1.4 – 2026-12-22

- Fix: the taskbar icons stay in place for as long as the Start menu (Windows key) or search is
  open. 0.1.3 only delayed the jump by 3 seconds.

## 0.1.3 – 2026-12-18

- Fix: the taskbar icons no longer jump onto the clock area or other widgets while the Start menu
  (Windows key) or search is open.

## 0.1.2 – 2026-12-18

- New icon: crossed-out headphones while sound is off (deafened).
- If the saved Discord sign-in lacks the camera / screen share permissions, VoiceBar shows a
  notification; click it and accept in Discord.

## 0.1.1 – 2026-12-18

- Camera and screen share icons use Discord's `VIDEO_STATE_UPDATE` / `SCREENSHARE_STATE_UPDATE`
  events (new scopes: press **Connect** once after updating).
- The full-screen overlay is moved by dragging it (replaces corner settings); smaller by default.
- Notification when a game uses exclusive full-screen mode.

## 0.1.0 – 2026-12-18

- First version: microphone, camera and screen-share icons on the taskbar.
- Overlay over full-screen apps with configurable corner, distance and size.
- Settings window with live preview, start with Windows (on by default).
- Watchdog with safe mode, one-click uninstall.
