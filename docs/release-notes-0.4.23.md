# Pocket XR for Windows 0.4.23

- **Screens that went black again and again on start.** On a GPD Pocket 4 with an XREAL One Pro, the screens
  could go black and come back a dozen times when Pocket XR started, and the laptop's own screen was left at the wrong
  size. When the glasses switched to Steady mode, Windows copied a floating screen onto the laptop's screen (as Win+P,
  Duplicate does). Pocket XR took the copy for a lost screen and made its screens again, and Windows copied it again.
  Pocket XR now knows the screen is still there, asks Windows to extend the desktop instead (as Win+P, Extend does)
  and only turns the laptop's screen off once nothing is copied onto it. Reported by a tester with logs. Tried with
  checks and builds, not yet on a laptop or with glasses.
- **A way out: Ctrl+Alt+Backspace.** It quits Pocket XR and puts this PC's screen, the displays and the glasses back as
  they were, with nothing to see or click. Unplugging the glasses still puts the screens back too. You can change the
  keys in Settings like any other shortcut.
- **Depth between windows** (Settings, Picture, 3D, off unless you turn it on). In 3D side by side each window sits a
  little behind the one in front of it, with the desktop behind them all. Contributed by Felix3322 (PR 42). Checked
  off screen to within half a pixel, not yet tried on glasses.

Everything else is as in 0.4.22.

## Install

1. Download `PocketXR-Windows-0.4.23.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. It is not signed yet, so Windows may say
   "Windows protected your PC": choose **More info**, then **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
