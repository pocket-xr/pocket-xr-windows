# Pocket XR for Windows 0.4.32

- **The glasses are no longer drawn faster than they can show.** In a tester's logs Windows sometimes let Pocket XR draw
  thousands of pictures a second, which keeps the graphics card busy for nothing. Pocket XR now waits between pictures
  when that happens, and follows the display again as soon as Windows does. Why Windows lets go at those moments is not
  known yet.

**Not yet tried:** this has not been tried on glasses. It is checked with the core checks and a Windows build. If something
is not right, use **Send logs to Mike** in the menu.

Everything else is as in 0.4.31.

## Install

1. Download `PocketXR-Windows-0.4.32.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. If Windows says "Windows protected your PC",
   choose **More info**, check that the publisher is **Open Source Developer Michael Haye**, then choose **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
