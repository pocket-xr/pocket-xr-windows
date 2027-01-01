# Pocket XR for Windows 0.4.41

Everything here is from Pierre Zammit's test of 0.4.40 with an XBX A01+ and a laptop's camera.

- **Calibration sounds play on every output.** Pierre heard nothing with the volume up. Pocket XR had played the sounds
  and Windows reported no error, so the cause is not known yet. They now play on the glasses and the PC's own speakers together
  (not on virtual outputs such as audio cables),
  the outputs are woken first, and Settings, Head tracking shows what became of the last sound. Turn off **Play them on every
  output** to use only the one Windows is set to.
- **Hand sensitivity.** In Settings, Hands, **Sensitivity** moves the pointer further for the same move of your hand, so
  you can stay well inside the camera's view.
- **Trackball.** Also in Settings, Hands. Your hand pushes the pointer along. Close your hand or take it out of view while
  it moves and the pointer rolls on and slows down. Open it near the middle to push again. **Friction** sets how soon it stops.
  Both need a camera that faces you.
- **Scroll direction** is now a plain choice between Mouse and Touch screen, with what each does.
- **The horizon in Head tracking** stays level and the mark in the middle leans with your head.

**Not yet tried:** none of this has been tried with glasses or a live camera yet.

Everything else is as in 0.4.40.

## Install

1. Download `PocketXR-Windows-0.4.41.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
