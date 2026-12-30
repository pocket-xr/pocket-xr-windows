# Pocket XR for Windows 0.4.35

One change, from Pierre Zammit's report and logs on 0.4.33 with an XREAL XBX A01+.

- **Use only the glasses turns off a monitor too.** The switch (Settings, Screens) only knew a laptop's built-in screen, so
  on a PC running on a monitor it did nothing. Now every screen of the PC's own goes off while your screens are shown in
  the glasses, and they all come back when Pocket XR stops, the glasses are unplugged or you turn the switch off. Win+P
  brings them back at any time.
- With a laptop and a monitor both on, the monitor used to stay on. Now both go off.

**Not yet tried:** this has not been tried with a real monitor and glasses. It is checked with the core checks and a
Windows build. Some monitors drop off and come back when their picture stops, and Windows may then turn them on again. If
yours stays on, use **Send logs to Mike** in the menu.

Everything else is as in 0.4.34.

## Install

1. Download `PocketXR-Windows-0.4.35.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
