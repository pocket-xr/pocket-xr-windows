# Pocket XR for Windows 0.4.30

- **Head tracking for the VITURE Pro.** The Pro speaks an older protocol than the Beast, and Pocket XR only asked in the
  Beast's, so the Pro never answered. It now asks in the Pro's own, as Pocket XR for Mac does, where a tester's Pro
  works. The Pro XR, Luma, Luma Pro and Luma XR speak it too. Turn it on in **Settings, Experimental** ("Head tracking
  for XREAL Air, XBX A01 and VITURE (USB HID)"). Reported by a tester.
- **Full height on VITURE's 1920 x 1200 glasses.** A Luma Ultra, Luma, Luma Pro, Luma XR or Beast that comes up in 1080p
  is now asked for 1920 x 1200 at its fastest rate, if Windows offers it. Asked once each time the glasses appear, so a
  size you choose after that stays.
- **Floating screens with a newer SudoVDA.** A tester's virtual display driver (SudoVDA 0.5.0) refused every floating
  screen with error 122. Pocket XR now asks again with the extra room that error is about. This should fix it, but it
  has not been tried with that driver.
- **Luma Ultra: still no head tracking on Windows.** Its motion can only be read by VITURE's own software. Settings, the
  tour and the Glasses report now say so instead of pointing to the switch.

**Not yet tried:** none of this has been tried on glasses on a PC. It is checked with the core checks and a Windows
build. If something is not right, use **Send logs to Mike** in the menu.

Everything else is as in 0.4.29.

## Install

1. Download `PocketXR-Windows-0.4.30.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. It is not signed yet, so Windows may say
   "Windows protected your PC": choose **More info**, then **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.

This version is not signed. We are asking [SignPath Foundation](https://signpath.org) to sign Pocket XR for Windows.
