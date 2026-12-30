# Pocket XR for Windows 0.4.33

Four changes for using only the glasses, all asked for by Pierre Zammit, who used an XREAL XBX A01+ with a laptop's screen
off.

- **Windows no longer stay out of reach behind your Space.** The glasses have a display of their own in Windows, and your
  Space covers it. Windows left there now move to your main display within a second or two, and the pointer is kept off it.
  Full screen apps are not moved, and Windows may refuse to move an app run as administrator.
- **Recentre keeps the height you chose.** Drag the screens up or down, and Recentre only turns them back in front of you.
  If you look well away from them it brings them all the way to you, as before. **Line up** in the control panel puts them
  back level.
- **Help against drift.** In Settings, Head tracking, press **Calibrate** and lay the glasses down still for about 15
  seconds. It works best after they have been plugged in for five minutes, and it is remembered for that model. If the
  screens still creep sideways, use **Drift trim** below it.
- **The menu by the clock scrolls** when it is taller than your screen, so Settings and Quit can always be reached.

**Not yet tried:** none of this has been tried on glasses. It is checked with the core checks and a Windows build, and
moving a window was tried on a PC with test windows. If something is not right, use **Send logs to Mike** in the menu. The
logs now show the drift too.

Everything else is as in 0.4.32.

## Install

1. Download `PocketXR-Windows-0.4.33.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
