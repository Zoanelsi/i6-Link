# i6 Link

**Fly FPV simulators with your FlySky FS-i6 — just a trainer-port audio cable, no USB dongle.**
A modern alternative to SmartPropoPlus for Windows.

![Main window](docs/1-main.png)

## How it works

```
FS-i6 trainer port → audio cable → PC mic/line-in (or a cheap USB sound card)
→ i6 Link decodes the PPM signal → virtual joystick (vJoy) → any simulator
```

The radio sends ~50 frames per second. i6 Link smooths out jitter and predicts the motion
between frames, so the game gets smooth stick movement at 1000 Hz instead of 50 Hz steps.

## Features

- Setup wizard that finds the radio's input automatically
- Calibration wizard
- Smoothing + motion prediction with simple presets (Smooth / Balanced / Fast) and fine sliders
- Per-axis reverse, dead zone, softer center (expo), axis mapping; AETR / TAER channel layouts
- Switches → joystick buttons (hold / pulse)
- Profiles for different simulators
- Signal quality indicator, tray mode, start with Windows
- English and Russian interface
- Installer that sets up the vJoy driver for you (and removes it on uninstall only if it installed it)

| Settings | Axes |
|---|---|
| ![Settings](docs/2-settings.png) | ![Axes](docs/3-axes.png) |

## Download

**[Latest release](../../releases/latest)** — `i6-Link-Setup-<version>.exe` (Windows 10/11).

**Worried about running an .exe from a stranger? Totally fair — check it yourself on
[virustotal.com](https://www.virustotal.com) before running.** The SHA256 of each file is listed in the release notes.

The installer isn't code-signed (certificates are expensive for a hobby project), so Windows SmartScreen
may warn you: click **More info → Run anyway**.

## What you need

- FlySky FS-i6 (other radios with PPM trainer output should work too: 4–12 channels)
- A cable from the trainer port to a 3.5 mm audio plug
- A microphone / line input (a cheap USB sound card works great)

## Building from source

.NET Framework 4 + the C# compiler that ships with Windows (`csc.exe`), no Visual Studio needed:

```powershell
.\build.ps1            # builds i6Link.exe
.\build.ps1 -Install   # builds and installs to %LOCALAPPDATA%\Programs\i6 Link
```

The installer (`build-setup.ps1`) also needs the vJoy setup file in `..\vjoy-install`.

## History

This project grew step by step — from a first test window to a full app with an installer. See [HISTORY.md](HISTORY.md)
and the commit history.

## Support

This is a hobby project, provided as is, without guarantees. **Use at your own risk.**
The installer adds the vJoy driver; you can remove everything via Windows Settings → Apps.
Bug reports are welcome, but fixes may take time.

## Authors and license

Idea, requirements, testing on a real radio: **Xar0uk1** (copyright holder).
Code: written with **Claude** (AI by Anthropic) under the author's direction. See [AUTHORS.txt](AUTHORS.txt).

License: [GPL-3.0](LICENSE). vJoy is a separate driver by Shaul Eizikovich et al. (MIT).
"FlySky" and "FS-i6" are trademarks of their owner; this project is not affiliated with it.
