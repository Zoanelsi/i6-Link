# How i6 Link was made

i6 Link started as "FlySky FPV": a way to fly FPV simulators with a FlySky FS-i6 without buying a USB dongle.
The radio was connected through its trainer port and an audio cable to a USB sound card, and the program had
to turn that sound into a joystick. Every step below was tested on a real radio before moving on.

## 1. First working version
Capture sound from the audio input (WASAPI), find the PPM pulses in it, decode the channels,
send them to a vJoy virtual joystick. A simple window shows the sticks.
The first problem: the radio sends only ~50 frames per second, and raw values jitter.
Fix: a One Euro filter for smoothing plus motion prediction between frames, output to vJoy at 1000 Hz.

## 2. Calibration
A calibration wizard: move the sticks to their limits, leave them centered — and every radio maps correctly.

## 3. Code split into modules
One big file became Audio, Ppm, VJoy and Engine. The window was redrawn with GDI+ in a dark style.

## 4. Direct2D
The window should draw at the monitor's full refresh rate (240 Hz here), so the sticks look as smooth as they feel.
Measured on an RTX 3080:
- GDI+ topped out at ~145 FPS using half a CPU core;
- WPF gave only ~214 FPS even with an empty window — dropped;
- Direct2D with v-sync: a full 240 FPS at about a quarter of a core.

So the main window moved to raw Direct2D/DirectWrite through COM interop.
(Lesson learned: COM array parameters need `[MarshalAs(LPArray)]`, otherwise gradients render black.)

## 5. FlySky FPV 1.5 — a real app
- "Axes" window: which channel goes to which axis, reverse, dead zone, expo, curve preview
- Tray mode and start with Windows
- Signal quality indicator (how many frames arrive intact)
- Switches bypass smoothing, so they react instantly
- vJoy hidden as a "sub-driver", the joystick gets its own name
- A one-file installer with its own uninstaller
- A first-run wizard that scans all inputs and finds the radio itself

Tried and removed: sound effects for signal loss — none of the versions felt right.

## 6. FlySky FPV 1.6
- English interface (every text is in both languages, chosen from the Windows language)
- Settings window: presets and sliders for how the sticks feel, buttons, profiles, program options
- Switches as joystick buttons (hold / pulse), profiles for different sims
- Support for other radios: 4–12 channels, any pulse polarity
- "Save report" button for bug reports

## 7. i6 Link 1.7.0
- Renamed to **i6 Link**; the installer moves old settings, shortcuts and autostart automatically
- AETR / TAER channel layouts
- Lower delay: prediction tuned so the sticks don't feel steppy and don't lag
  (average delay on quick flicks 13 → 10.5 ms)
- The window skips frames that would look identical and stops drawing when it's covered:
  CPU use of the window thread at rest dropped from 41% to 10% of a core
- Many fixes found in a bug hunt: uninstall order, profile loading, PPM sync for 8–12 channel radios

## What's next
Feedback from real users decides. Ideas so far: a "How to connect" guide inside the app,
Mode 1 stick display, more than two switches on screen.
