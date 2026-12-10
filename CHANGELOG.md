# Changelog

## 0.2.0

First build of LookLeap for Windows. It carries the same version number as the Mac app; the two are released together.

- Tray app: an eye next to the clock that opens a coloured control panel (on/off, calibration, camera, speed, edge behaviour, options, permissions, updates).
- The cursor jumps to the display you look at and returns to where it was on that display; a ring shows where it landed.
- Calibration with five dots per display; one calibration per arrangement of displays and per camera; it keeps learning from how the mouse is used.
- The camera is opened shared and read-only, so a video call is never blocked, and stays off with one display, while the PC is locked, asleep, in a remote session or showing a full-screen app, on battery if chosen, and when nobody is in view.
- No keyboard or mouse hooks, no administrator rights, no telemetry. The only network request is the update check.
- Update check against GitHub releases with one-click install; per-user installer.
- Developer switches for an end-to-end run without a camera or a second display (`--test-layout split`, `--replay`, `--autotest`, `--show-panel`), and `--selftest`.
- Not in this version: "Also bring that window to the front" (Windows restricts it; planned for later) and a changeable shortcut.
