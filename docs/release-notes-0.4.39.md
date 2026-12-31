# Pocket XR for Windows 0.4.39

Everything here is from Pierre Zammit's ideas after 0.4.37.

- **New hand gestures**, the same for the glasses' camera and a laptop's:
  - Pinch and let go: a click, always.
  - Pinch and move: scrolls, up and down or sideways.
  - Pinch, hold still for just over half a second, then move: drags a window, a scroll bar or a selection.
  - One palm closed and opened twice: recentres.
  - Both palms closed and opened together: opens or closes the launcher.

  The old palm and pinch gestures are gone, so a pinch no longer opens the launcher or recentres. If you would rather pinch
  and move to drag at once, as before, turn off **Scroll by pinching and moving** in Settings, Hands.
- **Hand tracking follows both hands**, not only one.
- **Calibrate counts down and makes a sound.** The seconds show while you lay the glasses down, the last three tick, and
  two rising notes say it worked. One low note says it did not. Useful when the glasses are your only screen.
- **Search in Settings.** Type a few letters in the box at the top left, or press Ctrl+F, and Pocket XR takes you to the
  setting and lights it up. It forgives a slip of the finger and knows some other names ("recenter", "still lock").
- **A Dead zone slider in place of Still lock** (Settings, Head tracking, Advanced). 100 holds the screens as Still lock did,
  lower lets smaller head movements through sooner, and Off holds nothing. Your Still lock choice is carried over.

**Not yet tried:** the gestures were checked on test pictures of hands, not with a live camera. The dead zone, the countdown
and the sounds have not been tried with glasses.

Everything else is as in 0.4.38.

## Install

1. Download `PocketXR-Windows-0.4.39.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
