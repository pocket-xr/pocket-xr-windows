# Pocket XR for Windows 0.4.21

- **Streaming to a phone or an Aura's puck from a PC with two graphics cards.** With the monitor plugged into one card
  (such as a Ryzen's own graphics) and another card beside it (such as an RTX), the stream either did not start or the
  phone showed a solid green screen. This PC's host now captures and encodes on the card your monitor is plugged into,
  and offers only the video formats that card can encode. Leave Pocket XR on **Let Windows decide** in Windows'
  Graphics settings: if Windows runs it on a card that cannot capture your monitor, the stream now stops and the log
  says why, instead of showing green.

Everything else is as in 0.4.20.

## Install

1. Download `PocketXR-Windows-0.4.21.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. It is not signed yet, so Windows may say
   "Windows protected your PC": choose **More info**, then **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
