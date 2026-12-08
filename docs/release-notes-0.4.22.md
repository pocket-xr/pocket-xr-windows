# Pocket XR for Windows 0.4.22

- **Use only the glasses.** A new setting in Settings > Screens, **Use only the glasses (turn off this PC's screen)**,
  switches a laptop's own screen off while the Space is on the glasses. Pocket XR puts it back when the setting is
  turned off, the glasses are unplugged or Pocket XR quits, and at the next start after a crash. External monitors are
  never touched, and it never turns off the only screen that is on. It is off unless you turn it on.
- **Screens that kept changing.** On some laptops the screens could switch on and off again and again while Pocket XR
  added or removed its screens. If Windows and Pocket XR keep changing the screens back and forth, Pocket XR now stops
  for a minute and writes the list of screens to its log. Each change to the screens is logged too.

Tried with checks and builds, not yet on a laptop that turns its own screen off.

Everything else is as in 0.4.21.

## Install

1. Download `PocketXR-Windows-0.4.22.zip` and unzip it anywhere (over an older version is fine: your settings are kept).
2. Open `PocketXR.exe`; it closes an older Pocket XR that is still running. It is not signed yet, so Windows may say
   "Windows protected your PC": choose **More info**, then **Run anyway**.

Pocket XR is a community project, not made by or affiliated with XREAL, VITURE, Parsec, Google, Moonlight, Sunshine or
Apollo.
