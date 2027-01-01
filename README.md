# Pocket XR for Windows

Your PC's apps on your XR glasses, as screens held still in space while you turn your head.

It is the Windows version of [Pocket XR](https://github.com/pocket-xr/pocket-xr), the free and open source spatial
desktop for Android phones, and a sibling of Pocket XR for Steam Deck and Pocket XR for Mac. Same glasses, same
rules, no account and no paid tier.

> **What has been tried.** Seen working on 17 November 2026 on a Steam Deck running Windows 11 with the XREAL Aura: floating
> screens in the glasses, held still by head tracking, in 3D. On 18 November 2026 a tester reported the XREAL 1S working on
> Windows 11 for hours, in normal and Steady mode. On 23 November 2026 a tester's XREAL XBX A01+ streamed head tracking
> on Windows (USB HID, after its control chip is woken; "your view moves"), and by 0.4.9 his report described the
> floating screens' shape in the glasses (portrait screens, fixed in 0.4.10); with 0.4.36 the glasses' buttons and
> turning off a PC's monitors work there too. The XBX A01 is untested. In December
> 2026 a tester's **XREAL Air** was found over USB but its display, which Windows names "Air", was not taken as the
> glasses ([#31](https://github.com/pocket-xr/pocket-xr-windows/issues/31), 0.4.16); 0.4.17 takes it, not yet tried
> with an Air. dann1551 has used an **XREAL One Pro** on a GPD Pocket 4 since December 2026, and his reports led to
> 0.4.23 to 0.4.28. Axyom got an **XREAL Air 2** working on an ASUS ROG Xbox Ally X, with head tracking through the
> USB HID switch, after a display name fix that is not in a release yet
> ([#64](https://github.com/pocket-xr/pocket-xr-windows/pull/64)). corvusmod's **VITURE Luma Ultra** shows hand tracking
> but no 6DoF yet ([#63](https://github.com/pocket-xr/pocket-xr-windows/issues/63)): it sends a PC no motion stream
> Pocket XR can read. On 25 December 2026 a tester's **VITURE Pro** gave no head tracking with 0.4.29; the protocol it
> speaks is in 0.4.30, not yet tried on a PC. Other glasses have not been tried yet.
> See "Where it stands" below.

## How it is meant to work

Pocket XR adds 1 to 6 screens to your PC (2 at first), beside its own screen. Move the pointer off the edge and it is on them:
drag apps there, click and type as usual. In your glasses, those screens float in front of you and stay put as you
turn your head. With glasses that do 3D side by side, they sit at a real depth.

Pocket XR lives in the notification area (the icons by the clock), under a small pair of glasses. A click opens the
**control panel**; a right click opens the menu.

- **Control panel**: what is plugged in, a map of the displays (click a screen to send the pointer there), a pad to
  drag the screens about and scroll to resize them, saved arrangements, the layout (side by side, main + side,
  stacked, theater), size, distance and curve, 3D and Steady mode (with its size and the gap between screens).
  Steady mode is remembered: if it was on, it comes back on when the glasses connect.
- **Settings**: a live picture of your Space, eye distance, brightness, the glow around the screen you look at, edge
  fade (a slider, 0 to 100%), tracking (Body Anchor or Smooth Follow), head scroll, the tracking readings, a Glasses report, settings saved
  to and restored from a file, a search box (Ctrl+F) that takes you to a setting by its name, open when you sign in, and a break reminder (a short note in the glasses after 20, 30,
  45 or 60 minutes of wearing them; off at first).
- **Taps on the glasses** (Settings, Head tracking; off by default; a tester's double taps recentre on Windows with an XBX A01+): tap the frame twice to
  recentre, three times for the next layout (the closest to the Steam Deck's "switch view": the layout is the one view
  change every model has, the same as Ctrl+Alt+L). Read from the glasses' own motion sensor, for every model whose head
  tracking Pocket XR reads, with the Steam Deck's detector and thresholds: a jolt of 0.8 g or more from the 30 ms
  average, quiet before it, back within 40 ms, while the head turns slower than 60 degrees a second, in runs of 2 or 3.
  Asked for by Pierre Zammit.
- **The XBX's own buttons** (Settings, Head tracking, while an XREAL XBX A01 or A01+ is plugged in): Menu, + and - each
  recentre, make the picture brighter or dimmer, go to the next layout, or do nothing. At first Menu recentres and + and
  - change the brightness. A press no longer counts as a tap on the glasses. As in Pocket XR for Steam Deck. A
  tester uses it on a PC with an XBX A01+. Asked for by Pierre Zammit.
- **Portrait screens** (Settings, Space): any floating screen turned on its side, 1080 x 1920, for code or long pages;
  Windows turns it, so apps lay out tall. Tried on a PC with Apollo's driver (turned and back, the capture's turn
  undone as for the Steam Deck's own panel); not yet in glasses or with Parsec's driver. Since 0.4.10 each screen is
  drawn the shape Windows has it, also after a change in Windows' own Display settings (checked by sums).
- **Up to six floating screens** (Settings, Space, Screens 1 to 6; the menu; + in the control panel): since 0.4.11,
  three before. Four to six have their own layouts (four to six across, main + sides, two rows, theater with further
  flanks). Fewer are offered when the virtual display driver makes fewer: SudoVDA makes its `maxMonitors` (10 unless
  set, and an Apollo's own screens count too), Parsec's driver 8. Checked by sums; nothing has run with more than 3
  screens yet.
- **Main display** (Settings, Space: This PC, then each floating screen): which screen is Windows' main display, where the
  taskbar and new windows go; one chosen in Windows' own Settings shows there too. Checked by sums; not yet on a real
  desktop or with glasses.
- **This PC's screen** (Settings, Space: Left, Below, Right, Above): where your PC's own screen sits next to the
  floating screens on the desktop, for the pointer. Below suits a laptop under the glasses' screens. Checked by sums;
  not yet with glasses.
- **Only the glasses, with the PC's own screen off**: windows left on the glasses' own display, which the Space covers, are
  moved to the main display about once a second, and the pointer is held off it (not when that display sits between other screens: then it is put back within a quarter of a second).
  **Use only the glasses** (Settings, Screens) turns off every screen of the PC's own, a monitor as well as a laptop's
  built-in one. Both work for a tester with an XBX A01+, on a laptop and on a PC with monitors.
- **Recentre and height**: Recentre brings the screens to where you look, up and down as well as sideways, as on the Steam
  Deck. With **Recentre follows head tilt** off (Settings, Head tracking) it only turns them sideways, and a height you
  gave them by hand is kept while you look within 25 degrees of them. Asked for by Pierre Zammit, who
  uses it with an XBX A01+.
- **Drift** (Settings, Head tracking): Calibrate measures the glasses' drift while they lie still and remembers it for that
  model; Drift trim turns the screens up to 6 degrees a minute against what is left. Calibrate counts down
  and plays a sound when it worked, for when the glasses are your only screen. From the Steam Deck app. Checked by
  sums; not yet with glasses. All three asked for by Pierre Zammit.
- **Dead zone** (Settings, Head tracking, Advanced): how much of a still head's small movement is held back, from off to
  100, which is the Still lock of earlier versions. Asked for by Pierre Zammit; not yet tried in glasses.
- **Win+Shift+S on a floating screen**: Windows' still snipping overlay covered the glasses' display too, so the glasses
  showed a still picture; Pocket XR now hides that one part of it, and the Space stays live while you snip. Tried on a
  PC with two monitors (the hidden monitor live, the other still snipping); not yet with glasses.
- **Use the glasses' buttons** (Settings, Glasses, Experimental): lets go of glasses tracked over USB HID so their own
  buttons work (brightness); on the XBX A01+ they come back only when the glasses reset themselves, 1 to 3 minutes.
- **Text size** (Settings, Picture: Standard, 125%, 150%): larger text on every screen, the screens as wide as before.
  Each screen keeps its 1920 x 1080 pixels and Windows draws it at 125% or 150% (its own per-display scale), so it has
  the room the Mac's 1536 x 864 and 1280 x 720 give and stays sharp. Also for the screens your phone streams. Logged
  for each screen. Set and read back on a virtual display (SudoVDA) on a PC; not yet seen in glasses.
- **Readability** (Settings, Picture; off by default; untested on glasses), as on the Mac: one floating screen at
  1440 x 810, 34 degrees wide, about 42 of its pixels a degree, as a 1080p pair of glasses like the XREAL Air shows (the
  usual screens are 48). Parsec's virtual display driver offers no 1440 x 810, so with it the nearest 16:9 size it
  offers is used (1600 x 900, 37.8 degrees wide) and the width is set from it, still about 42 pixels a degree. It changes only the screen
  count, the screens' width and screens moved by hand, keeps what they were, and puts exactly those back when turned
  off; both are logged with the values before and after. A phone streaming this PC with Readability on gets a screen
  three quarters of its size, drawn larger. After an idea by Dmitriy Cherdantsev, a Pocket XR for Mac tester.
- **Depth between windows** (Settings, Picture, 3D; off by default; untested on glasses): in 3D side by side, each
  window on a floating screen is drawn a little behind the one in front of it, and the desktop behind them all, so the
  windows stand apart as things at different distances do. The front window, the taskbar and menus stay at the screen's
  own distance; a maximised window looks exactly as it does without it. Each level back is the same step of
  1 / distance, so the same shift between the eyes on a near or a far screen: about 2.5 pixels a level at the usual
  amount, 5 at the most. Pocket XR reads only where the windows are and their order (no titles, nothing in them),
  about sixty times a second while it is on. Checked off screen (`PocketXR --render-space OUT.png --sbs --window-depth 1`
  says where each level should be for each eye and where it was drawn) and on a PC's own desktop
  (`PocketXR --window-depth`), to within half a pixel.
- **Tour**: eight steps, opens the first time.
- **Launcher** (Ctrl+Alt+Space), **Pocket mode** (Ctrl+Alt+K), a **game controller** as a remote.
- **Quit and put the screens back** (Ctrl+Alt+Backspace): a way out that needs nothing on screen. This PC's screen,
  the displays and the glasses go back as they were. Unplugging the glasses does the same for the screens.
- **Hand tracking** (Ctrl+Alt+H): a webcam that faces you makes an air trackpad, and glasses with a camera Windows
  can open aim a hand ray. The gestures are the same for both, as Pierre Zammit asked: pinch and let go clicks, pinch and
  move scrolls, pinch and hold still for a moment then move drags, one palm closed and opened twice recentres, and both
  palms closed and opened together open the launcher. A switch in Settings, Hands puts the older pinch and move to drag
  back. Scrolling goes the way the mouse wheel does when pressed in (hand down,
  further down the page); **Scroll direction** has Touch screen for the other way. With a webcam, **Sensitivity** moves the pointer further for the same move, and **Trackball** gives the pointer momentum: a slow hand carries it, a quick push makes it roll on, and moving against it or across it slows or turns it. A tester uses all of them with a laptop's own camera. It runs Google's MediaPipe hand models on the PC, with ONNX Runtime; the picture never leaves the PC.
  Seen working: the air trackpad with a Logitech C920 webcam. Not yet tried: the hand ray and the glasses' cameras.
- **Another computer in these glasses** (the menu and the control panel): another computer's desktop as one
  of the floating screens, streamed with Moonlight's protocol from Apollo, Sunshine or Pocket XR for Windows on that
  computer. For glasses plugged into this PC. Glasses on your phone open PC screens from Pocket XR on the phone. With
  no glasses plugged into this PC it says so instead of opening anything, and this PC never streams itself.
- **Let my phone stream this PC** (the control panel and the menu): this PC's screens on your phone's glasses, with no
  Apollo needed. It also does what the separate Pocket XR PC helper did (finding this PC, pairing with no typing,
  starting SteamVR for PC VR, Apollo's PINs), so that helper is no longer needed: on first start Pocket XR stops it,
  takes it out of Windows' start list, and keeps the phones it had paired.
- **Set up Apollo for PC screens** (the menu, or asked by the phone): Apollo instances so the phone gets up to 6 PC
  screens from this PC (3 before 0.4.11). The setup asks how many, 1 to 6; Enter keeps what is set up (3 the first
  time). PC screens 4 to 6 are on ports 51989, 52989 and 53989 (50989 is this app's own host). Untested with more
  than 3 live.
- Every control has a key that works in any app, all with Ctrl+Alt: R recentre, S Steady mode, = and - size,
  ] and [ distance, . and , curve, L next layout, Home next saved arrangement (its name shows in the glasses), D 3D, P pointer to the screen you look at, Space the launcher,
  K Pocket mode, H hand tracking. Page Up and Page Down bring the screen on the left or right to the middle
  (in Steady mode too, where holding Ctrl+Alt and moving the mouse also slides the row of screens).

## What it needs

- Windows 10 (2004) or Windows 11, 64-bit.
- A USB-C port that carries video (DisplayPort alternate mode), or an adapter that gives the glasses both video and
  USB data. Without video the glasses show nothing; head tracking still works.
- For the floating screens: a **virtual display driver**. Windows has no way for an app to add a monitor by itself;
  it takes a driver, and a driver takes an administrator to install once. Pocket XR uses
  **Parsec's Virtual Display Driver**: free, from Parsec Cloud, no Parsec app or account needed. Pocket XR shows how
  to get it ("Add floating screens", in the control panel), and notices it by itself once it is installed. It can
  also be installed with `winget install --id Parsec.ParsecVDD -e`. SudoVDA (the driver the Apollo streaming app
  installs) works too. Without a driver, the glasses show the PC's own screen. Pocket XR itself never asks for
  administrator rights, and is not made by or affiliated with Parsec.
- For **Let my phone stream this PC**: a graphics card that encodes video (AV1, HEVC or H.264). Tried on AMD
  graphics only; NVIDIA and Intel are untested. With SudoVDA on the PC, each stream gets a display of the phone's
  window shape; without it, the main display is streamed, scaled. Windows asks once whether Pocket XR may use the
  network: allow it on private networks.
- PC screens and the host use Moonlight's stream core, `native/moonlight` (moonlight-common-c, GPL-3.0), built into
  `moonlight-pxr.dll` with Zig's C compiler by `native/moonlight/build.ps1`.

What is new in each version: [docs/release-notes-0.4.42.md](docs/release-notes-0.4.42.md) and the notes beside it.

## Build

Needs the .NET 8 SDK.

```
dotnet run --project src/PocketXR.Checks
```

runs the checks of the shared logic (the same checks as Pocket XR for Mac; no glasses needed). Then:

```
dotnet build src/PocketXR -c Release
```

The [Build workflow](.github/workflows/build.yml) makes the whole download on GitHub's machines, from the same script
(`scripts/make-release.sh`).

## Check things without the app

```
PocketXR --usb                  the glasses on USB, the displays, the glasses' network link
PocketXR --imu-test 20          head tracking alone for 20 s: yaw and pitch, reports a second (only reads)
PocketXR --driver               is the virtual display driver there and answering (adds no display)
PocketXR --render-ui FOLDER     every window drawn to PNG files, with no glasses and no window
PocketXR --render-space OUT.png the Space drawn off screen as the glasses would get it (add --sbs for 3D)
PocketXR --window-depth         depth between windows on this PC's desktop: its windows' levels, and two test windows drawn in 3D off screen
PocketXR --stand-in 2           a test: monitor 2 stands in for the glasses' display
PocketXR --hands-test FILE      the hand detector on a picture: the hand's 21 points
PocketXR --hands-camera 15 C920 a camera and the hand detector alone for 15 s: what they see
```

The log is at `%LOCALAPPDATA%\Pocket XR\pocket-xr.log`; **Send logs to Mike** makes a zip of it in Downloads with
email addresses, your Windows user name and IP addresses (other than the glasses' own) taken out.

## What it sends to the glasses

Pocket XR reads the glasses' motion. On the Aura and the One series it also sends the settings Pocket XR on Android,
the Steam Deck and the Mac have already proven: 2D and 3D, Ultrawide, screen size, Spatial Anchor and follow mode. It
never sends a firmware command or a guessed one.

## Where it stands

See [docs/PLAN.md](docs/PLAN.md): what was seen working, on what, and when; what is written but has never run with
glasses; and what is not written yet.

## Thanks

- Pierre Zammit, for his XBX A01+ logs, which led to XBX A01 and A01+ support (0.4.0) and to waking their control chip
  first (0.4.1), and to finding its display (0.4.2); for his report of the control panel running off a second
  screen (0.4.3); for asking for taps on the glasses (0.4.4); and for the logs that showed his head tracking working
  and led to clearer logs (0.4.5); for finding that a new copy did not replace a running one (0.4.8); and for his list
  behind 0.4.9 (softer taps, the glasses' buttons, depth in 2D, this PC's side, snipping, portrait screens); and for
  finding portrait screens drawn the wrong shape and asking to choose the main display (0.4.10).
- A Reddit tester with the XREAL 1S, the first glasses tried besides the Aura (18 November 2026), whose asks led to the
  gap between screens in Steady mode and Steady mode being remembered (0.3.0).
- Dmitriy Cherdantsev, a Pocket XR for Mac tester, for the idea behind Readability (0.4.1, 0.4.6).
- thaerdr, for the XREAL Air report ([#31](https://github.com/pocket-xr/pocket-xr-windows/issues/31)).

## Code signing policy

Pocket XR for Windows is signed from 0.4.31 on, with an open source certificate from
[Certum](https://www.certum.eu). The [code signing policy](CODE_SIGNING.md) says who approves releases, what the app
sends over the network and how to take it off your PC.

## Licence

GPL-3.0, as Pocket XR. Pocket XR is a community project, not made by or affiliated with XREAL or VITURE.

The hand models in `src/PocketXR/Hands/Models` are Google's MediaPipe hand landmarker, Apache 2.0 (see the README
there). ONNX Runtime is Microsoft's, MIT licence.

The first Windows prototype (Python, November 2026) is kept in `pocketxr/` and `tests/` for its test notes; the app is
in `src/`.
