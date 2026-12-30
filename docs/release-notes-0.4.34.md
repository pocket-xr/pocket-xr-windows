# Pocket XR for Windows 0.4.34

One change, asked for by Pierre Zammit after trying 0.4.33 on an XREAL XBX A01+.

- **Recentre works up and down too.** Sit or lie how you like, look where you want the screens and recentre: they come to
  where you look, sideways and up or down, as in the Steam Deck app. A double tap on the glasses does the same. Before,
  Windows ignored a head less than 15 degrees up or down, and 0.4.33 also kept a height you had set by hand.
- If you liked it better sideways only, turn off **Recentre follows head tilt** in Settings, Head tracking. A height you
  set by hand is then kept.

**Not yet tried:** this has not been tried on glasses. It is checked with the core checks and a Windows build. If something
is not right, use **Send logs to Mike** in the menu.

**From 0.4.33, now tried on glasses:** Pierre says the last version worked. Their logs show windows moved out from behind the
Space, a double tap recentring, and a drift calibration taken.

Everything else is as in 0.4.33.

## Install

1. Download `PocketXR-Windows-0.4.34.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
