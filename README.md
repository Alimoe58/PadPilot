# PadTuner

**A free, open-source tool for game controllers on Windows.**
Button mapping, deadzones, Xbox / DualShock 4 emulation, gyro and touchpad mouse, profiles – and adaptive triggers and lightbar on the DualSense. Several controllers at once, in one small app.

![PadTuner – overview with quick switches and the live controller view](docs/images/overview.png)

> PadTuner is an independent project and is not affiliated with Sony, Microsoft, Nintendo, Valve or 8BitDo.

> **PadTuner used to be called PadPilot** (up to version 1.4). See [Coming from PadPilot](#coming-from-padpilot).

## Download

Get **`PadTuner.exe`** from the [latest release](../../releases/latest). The app itself is a single file – no installation, no .NET needed. Just run it.

Windows SmartScreen may warn you the first time because the file isn't code-signed: click **More info → Run anyway**.

### Requirements

- Windows 10 or 11, 64-bit
- A controller, over USB or Bluetooth – see below

Everything except emulation works right away. **Xbox / DualShock 4 emulation needs two separate drivers:**

| Driver | Needed for | |
|---|---|---|
| **[ViGEmBus](https://github.com/nefarius/ViGEmBus/releases)** | the virtual Xbox / DualShock 4 controller | required for emulation |
| **[HidHide](https://github.com/nefarius/HidHide/releases)** | hiding the real controller so games don't see two | optional, recommended |

PadTuner checks for both at startup. If ViGEmBus is missing, a note at the top of the window tells you so; the **Emulation** tab shows the state of both drivers with an **Install** button (via winget, asks for admin rights) and a link to the download page. Restart the PC if the installer asks for it.

Note: ViGEmBus is no longer actively developed by its author, but it keeps working on current Windows versions.

### Supported controllers

| Controller | Status |
|---|---|
| **PlayStation 5 DualSense** | Fully supported and tested, including adaptive triggers |
| DualSense Edge | Should work like the DualSense, not tested (the extra buttons aren't supported) |
| Xbox, PlayStation 4, Nintendo Switch, Steam, 8BitDo and other controllers [SDL](https://github.com/libsdl-org/SDL) knows | **Experimental** |

*Experimental* means: I don't own these controllers. The support was only tested with virtual ones, so expect rough edges – [reports](#reporting-problems) are very welcome, also if everything works. PadTuner only shows what the connected controller can do; for example, there is no lightbar page for an Xbox controller. Adaptive triggers only exist on the DualSense.

## Reporting problems

Open **Settings → Support → Copy diagnostics** and paste the text into a [new issue](../../issues/new). It contains the PadTuner and Windows version, controller model and connection type, driver versions and the main settings – nothing personal. This is especially helpful for every controller other than the DualSense, as I can't test those myself.

If PadTuner ever crashes, it writes the details to `%AppData%\PadTuner\crash.log` (your user name and folders are replaced by placeholders) and adds the last error to the diagnostics automatically.

## Privacy

PadTuner doesn't collect or send any data. The only network request is the optional update check: at startup it asks the GitHub API for the latest PadTuner release (switch it off in **Settings → Updates**).

## Updating

When a new version is out, PadTuner shows a banner. **Update now** downloads the new `PadTuner.exe` from this repository's releases, checks it against the SHA-256 checksum GitHub publishes for the file, puts it in place of the running one and restarts – settings and profiles are kept. Nothing is downloaded until you click. If PadTuner is in a folder it may not write to (e.g. `C:\Program Files`), the banner offers the download page instead.

### Coming from PadPilot

The update PadPilot offers is PadTuner; its button opens the download page. Download `PadTuner.exe` there and start it: it takes over PadPilot's settings, profiles and autostart, and you can delete `PadPilot.exe`. If PadPilot already updated itself to 2.0, the file is still called `PadPilot.exe`; that works fine too. The old settings folder `%AppData%\PadPilot` is left untouched.

## Features

| | |
|---|---|
| **Inputs** | Live view of every button, stick, trigger, the touchpad and motion sensors; battery and charging status; USB and Bluetooth with automatic reconnect; button names and drawing match the connected controller |
| **Several controllers** | Each connected controller has its own profile and its own virtual controller; PadTuner remembers which profile belongs to which controller |
| **Button mapping** | Remap any button to another button, a key or key combination, a mouse click or scroll, or a special action (mute the microphone, next profile, turn off the controller); sticks as mouse, WASD or arrow keys – for games without controller support |
| **Combinations and gestures** | Hold a button (or a finger on the touchpad) and press another one, double or triple tap, or swipe over the touchpad in four directions – each with its own action; optional turbo that repeats it while you hold the button |
| **Sticks & deadzones** | Inner and outer deadzones (round or cross-shaped) for both sticks and both triggers, stick drift display, circularity test |
| **Lightbar & LEDs** | *(DualSense, partly DualShock 4)* Colour field with intensity and brightness, effects (breathing, rainbow, battery level); player LEDs; mic LED; rumble test |
| **Triggers** | *(DualSense)* Adaptive triggers with 8 modes (resistance, section, weapon, vibration, slope, bow, gallop, machine), ready-made presets as cards, and a graph of the resistance along the pull with the live trigger position |
| **Emulation** | Games see an Xbox 360 or DualShock 4 controller – as DualShock 4 including touchpad and motion sensors (gyro aiming); game rumble is passed on to the controller; the real controller can be hidden automatically with HidHide; a hint appears when Steam Input might read the controller too |
| **Mouse** | *(Controllers with touchpad or gyro)* Touchpad as mouse (move, click, right-click, two-finger scroll, tap to click); gyro as mouse with activation button and calibration |
| **Mods** | Games and mods can control triggers, lightbar, LEDs and rumble via UDP or a text file – see [docs/MOD-PROTOKOLL.md](docs/MOD-PROTOKOLL.md) |
| **Profiles** | Save complete setups (e.g. "Desktop", "Shooter") and switch from the window or the tray menu – or link a game's `.exe` to a profile and PadTuner switches automatically while the game runs; export and import profiles to share them |
| **Battery & power** | Low-battery warning (notification and blinking lightbar); turn a Bluetooth controller off with one click or automatically when it isn't used |
| **Convenience** | Update check against GitHub releases, start with Windows, minimize to tray, English and German UI |

<p>
  <img src="docs/images/triggers.png" width="49%" alt="Triggers: preset cards and the resistance graph">
  <img src="docs/images/lightbar.png" width="49%" alt="Lightbar: colour field, effects and LEDs">
</p>
<p>
  <img src="docs/images/emulation.png" width="49%" alt="Emulation: drivers, virtual controller and HidHide">
  <img src="docs/images/deadzones.png" width="49%" alt="Sticks and deadzones">
</p>

## Sharing profiles

Every profile is a plain JSON file: trigger settings, lightbar, button mapping, deadzones, emulation mode and the linked game(s). On the **Profiles** page, use **Export active…** to save one and **Import…** to add one someone shared – it becomes a new profile named after the file. Settings that belong to your own controller or PC (gyro calibration, language, window options) are never part of a profile. Imported files are checked: anything that isn't a PadTuner profile is rejected, and impossible values are dropped or limited.

## For mod developers

Send a JSON message to `127.0.0.1:6970` (UDP):

```json
{ "lightbar": "#FF0000", "rightTrigger": { "mode": "weapon", "start": 2, "end": 6, "strength": 8 } }
```

Every field is optional, every packet gets a status reply. The full protocol with examples for PowerShell, Python and C# is in [docs/MOD-PROTOKOLL.md](docs/MOD-PROTOKOLL.md) (German).

## Building from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
dotnet build
dotnet test
dotnet run --project src/PadTuner.App
```

Single-file release build:

```bash
dotnet publish src/PadTuner.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

Project layout:

```
src/PadTuner.Core/        controller protocol, emulation, mouse, mods (no UI)
src/PadTuner.App/         WPF app
tests/PadTuner.Core.Tests xUnit tests for the core
tests/PadTuner.App.Tests  xUnit tests for profiles, mapping UI logic and translations
packaging/winget/         winget manifest generator
docs/                     protocol notes and mod protocol (German)
```

## How it works

PadTuner talks to the DualSense directly over HID. The report layout follows the openly documented
Linux kernel driver `hid-playstation`; on Bluetooth, output reports carry a CRC32 checksum.
All other controllers are read through [SDL](https://github.com/libsdl-org/SDL).
Virtual controllers are created with ViGEmBus, real ones are hidden with HidHide.

## License

PadTuner is released under the [MIT License](LICENSE). Third-party libraries and trademarks: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
