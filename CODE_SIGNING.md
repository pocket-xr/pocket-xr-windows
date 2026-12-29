# Code signing policy

Pocket XR for Windows is signed from 0.4.31 on, with an open source code signing certificate from
[Certum](https://www.certum.eu). Windows shows the publisher as **Open Source Developer Michael Haye**. Earlier releases
are not signed.

## What is signed

Only Pocket XR's own files, `PocketXR.exe` and `moonlight-pxr.dll`, built from this repository with
`scripts/make-release.sh`. Mike signs them on his own PC with `scripts/sign.ps1`, and the private key stays with Certum.
Files made by others are listed in `THIRD-PARTY.txt` in the download and keep their own signatures, if any.

## Who does what

- **Committers and reviewers:** [Mike Haye](https://github.com/mhaye20). Changes from anyone else come as pull requests,
  and are reviewed before they are merged.
- **Approver:** [Mike Haye](https://github.com/mhaye20). Each release is approved by hand before it is signed.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the
person installing or operating it. There are no accounts, analytics or automatic reports.

What you can ask it to do over a network:

- **Another computer in these glasses** and **Let my phone stream this PC** send picture, sound and input between your
  own devices.
- **Set up Apollo for PC screens** downloads [Apollo](https://github.com/ClassicOldSong/Apollo) from GitHub if it isn't
  installed. If you say yes to using it away from home, it also downloads and signs in
  [Tailscale](https://tailscale.com/privacy-policy).
- **Send logs to Mike** makes a zip in your Downloads folder and opens an email. Nothing goes until you attach the zip
  and send it.

Pocket XR also talks to the glasses over USB, which is how head tracking works.

## Taking it off your PC

There is no installer, so there is nothing in Windows' list of apps.

1. In Settings, turn off **Open when I sign in to Windows**, then quit Pocket XR.
2. If you set up PC screens with Apollo, stop them and remove their sign-in task by running this in PowerShell:
   `powershell -ExecutionPolicy Bypass -File "C:\Program Files\Pocket XR\PocketXR-PC-Screens.ps1" -Remove`. Apollo,
   Tailscale and Parsec's display driver are separate programs, removed in Windows' Settings, Apps.
3. Delete the folder you unzipped. To delete your settings and logs too, delete `%LOCALAPPDATA%\Pocket XR`.

## Something wrong?

If a signed file looks wrong or unsafe, open an
[issue](https://github.com/pocket-xr/pocket-xr-windows/issues).
