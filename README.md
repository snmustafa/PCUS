<p align="center">
  <img src="src/PCUS/Assets/pcus-logo.png" width="112" alt="PCUS logo" />
</p>

<h1 align="center">PCUS — PC Control Center</h1>

<p align="center">
  <b>See your computer's pulse on one screen.</b><br/>
  A modern, lightweight, real-time hardware monitor for Windows.<br/>
  CPU · GPU · RAM · Storage · Motherboard · Cooling
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download PCUS-Setup.exe</b></a> ·
  <a href="#installation">Installation</a> ·
  <a href="#how-to-use">How to use</a> ·
  <a href="#build-from-source">Build from source</a>
</p>

<p align="center">
  <a href="https://buymeacoffee.com/snmustafa"><img src="https://img.shields.io/badge/Buy%20me%20a%20coffee-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Buy me a coffee" /></a>
</p>

---

<p align="center">
  <img src="docs/screenshots/dashboard.png" alt="PCUS dashboard" width="100%" />
</p>

## What is PCUS?

PCUS (PC Control Center) is a free, open-source Windows app that monitors all of your hardware **live**. It shows how hot your CPU is, how hard your graphics card is working, how fast your fans spin, how healthy your SSDs are and how your RAM is used — all in one clean, pure-black dashboard.

- **Single file** – no installer wizard, no .NET to install. Download `PCUS.exe` and run it.
- **Real data only** – if a value can't be read, PCUS says *"Not available"* instead of showing a made-up number.
- **Lightweight** – sensors are read on a background thread, so the interface never freezes. While PCUS sits in the system tray, the interface is unloaded and memory is returned to Windows.
- **Private** – no telemetry, no ads, no accounts required. PCUS only goes online to check the latest GPU/CPU driver versions (vendor sites and this repository's `drivers.json`) and, if you sign in, to back up your settings to *your own* Google Drive or GitHub account.
- **English / Türkçe** – switch the app language instantly in Settings.

## Features

| Section | What it shows |
|---|---|
| **Home** | CPU, GPU, RAM, storage and motherboard cards updated every second. Cards change color with temperature. The GPU drawing matches the real fan count (1/2/3) and its fans spin at the real fan speed. The motherboard diagram shows installed RAM and used USB ports. Click any card to open its detail page. |
| **Processor** | Usage, temperature (with session maximum), clock, power, voltage; load, clock and temperature of every core; 5-minute history charts; architecture, process node, L1/L2/L3 cache; a link to PassMark results. |
| **Graphics Card** | Usage, temperature and hotspot, VRAM, power, voltage, every fan's RPM, live charts, architecture, memory type, memory bus and bandwidth, driver, DirectX and Vulkan support. |
| **Memory** | Used / free / virtual memory, usage history, channel mode, brand, part number, capacity, speed and slot of every module, plus empty slots. |
| **Storage** | Every drive side by side: health (SMART / NVMe), temperature, live read/write speed, power-on time, wear, errors, partitions and every SMART value the drive reports. |
| **Motherboard** | Model, chipset, BIOS, socket, UEFI / Secure Boot / TPM / virtualization status, expansion slots, SATA/M.2 connectors, connected USB devices, temperature / fan / voltage sensors. |
| **Cooling & Fans** | Motherboard, pump, GPU and USB-cooler fans with RPM, duty and history; all temperatures in one list; liquid-cooler detection. |
| **System Info** | Windows version, uptime, a one-click copyable hardware summary, developer info and a Buy me a coffee link. |
| **Drivers** | Graphics card and processor/chipset drivers only: installed version, latest version, *Up to date / Outdated / Missing* status and the official NVIDIA / AMD / Intel download link. |
| **Live overlay** | On by default (can be turned off): tiny always-on-top text in a screen corner, e.g. `CPU 55°C · 5%  \|  GPU 48°C · 12%  \|  RAM 42%`. Click-through, semi-transparent, customizable in Settings. |
| **Account** | Sign in with Google or GitHub to back up and restore your settings. |
| **System tray** | Hover the tray icon to see CPU/GPU temperature and usage and RAM at a glance. Right-click to toggle the live overlay. |

## Screenshots

| Processor | Graphics Card |
|---|---|
| <img src="docs/screenshots/processor.png" alt="Processor page" /> | <img src="docs/screenshots/graphics-card.png" alt="Graphics card page" /> |
| **Memory** | **Storage** |
| <img src="docs/screenshots/memory.png" alt="Memory page" /> | <img src="docs/screenshots/storage.png" alt="Storage page" /> |
| **Motherboard** | **Cooling & Fans** |
| <img src="docs/screenshots/motherboard.png" alt="Motherboard page" /> | <img src="docs/screenshots/cooling.png" alt="Cooling and fans page" /> |

## Installation

1. **Download** `PCUS-Setup.exe` from the [latest release](../../releases/latest).
2. **Run it** and follow the steps. Windows asks for **administrator permission** — click **Yes**. PCUS needs it to read CPU temperature, SMART data and motherboard sensors.
3. **SmartScreen warning?** If you see *"Windows protected your PC"*, click **More info → Run anyway**. This appears because the installer is not code-signed yet.
4. **That's it.** PCUS is installed to `C:\Program Files\PCUS`, gets a Start menu (and optional desktop) shortcut and appears in *Settings → Apps* / *Control Panel → Programs and Features*, where you can uninstall it. On first launch PCUS:
   - silently installs the signed **PawnIO** sensor driver if the CPU temperature can't be read,
   - enables **Start with Windows**: after a restart it starts quietly in the tray (and shows the live overlay in the top-right corner). You can turn this off in Settings.

**Portable version:** `PCUS.exe` from the same release runs without installing. Keep it in a permanent folder (not Downloads).

**Requirements:** Windows 10 or 11 (64-bit), administrator rights.

> **Tip:** Keep `PCUS.exe` in a permanent folder (for example `C:\Programs\PCUS`) rather than Downloads. Moving it later is fine — PCUS updates its startup entry to the new location on the next launch.

## How to use

### Home
When PCUS opens you see five cards: **Processor** (green), **Graphics Card** (red), **Memory** (purple), **Storage** (yellow) and **Motherboard** (pink). Values update every second. The processor card changes color with temperature: green when normal, yellow when warm, red when hot. **Click any card** to open that component's detail page.

### Sidebar
Use the sidebar on the left to switch pages: Home, Processor, Graphics Card, Memory, Storage, Motherboard, Cooling, Drivers and System. The gear icon at the bottom opens **Settings**.

### System tray (bottom-right corner)
- Closing the window with **X** does not quit PCUS — it keeps running as a tray icon.
- **Hover** the icon to see CPU and GPU temperature/usage and RAM usage.
- **Click** the icon to open the window again.
- **Right-click** the icon for *Open*, *Start with Windows* and *Exit*.
- Icon not visible? Windows may hide new icons behind the **^** arrow. Drag the PCUS icon from there onto the taskbar.

### Settings
| Setting | What it does |
|---|---|
| **Language** | English / Türkçe, applied instantly. |
| **Start with Windows** | PCUS starts quietly in the tray when you sign in. |
| **Minimize to system tray on close** | When off, the X button quits PCUS completely. |
| **High temperature notifications** | Notifies you when the CPU or GPU exceeds the hot limit (at most once every 10 minutes). |
| **Refresh rate** | Refreshing less often uses fewer system resources. |
| **Temperature limits** | Set the "Warm" and "Hot" thresholds; card colors and notifications follow them. |
| **Sensor driver** | Shows the PawnIO driver status (installed, running, reachable); use **Install / Repair** if something is wrong. PCUS also repairs it automatically. |
| **Live usage overlay** | Turn the corner overlay on/off; choose which values it shows, its corner, opacity and size. |
| **Account** | Sign in with Google or GitHub, back up / restore settings, automatic backup. |
| **PCUS resource usage** | PCUS's own RAM and CPU usage, live. |
| **Log files** | Opens the folder with `pcus.log` if you need to report a problem. |

### FAQ
- **CPU temperature shows "Not available".** Make sure PCUS runs as administrator, then go to Settings → Sensor driver → **Install / Repair**. If Windows *Memory integrity* or an anti-cheat blocks the driver, PCUS falls back to other sources: the motherboard's CPU sensor, or HWiNFO, AIDA64, Core Temp or LibreHardwareMonitor if one of them is running (for HWiNFO enable *Shared Memory Support*). The Processor page shows which source is used.
- **The overlay is not visible in a game.** Like other overlays that are normal windows, it is not drawn over *exclusive* fullscreen. Use *borderless / windowed fullscreen* in the game.
- **Which drivers are checked?** Only graphics card drivers (NVIDIA, AMD, Intel) and processor platform drivers (AMD Chipset Software, Intel Chipset Device Software, Intel Management Engine).
- **My antivirus warned me.** Monitoring tools that access sensors at a low level (HWiNFO, LibreHardwareMonitor, etc.) sometimes trigger false positives. The full source code is in this repository, so you can review it and build it yourself.
- **Some values never appear.** Not every motherboard or laptop exposes every sensor. PCUS never makes up values it can't read.
- **How much RAM does PCUS use?** See it live in Settings → *PCUS resource usage*. While in the tray, the interface is unloaded and memory is returned to Windows.

### Uninstall
Open *Settings → Apps* (or *Control Panel → Programs and Features*), select **PCUS - PC Control Center** and click **Uninstall**. The uninstaller closes PCUS, removes its startup entry and asks whether to delete your settings. The PawnIO driver is listed separately and can be removed the same way.

## Build from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer) on Windows:

```bat
git clone https://github.com/snmustafa/PCUS.git
cd PCUS
build.bat
```

`build.bat` downloads the PawnIO installer, builds a single self-contained `dist\PCUS.exe`, builds the installer `dist\PCUS-Setup.exe` (it downloads [Inno Setup](https://jrsoftware.org/isinfo.php) into `tools\` the first time) and starts PCUS. To enable Google/GitHub sign-in in your build, follow [docs/LOGIN_SETUP.md](docs/LOGIN_SETUP.md) first. You can also open `PCUS.sln` in Visual Studio 2022; run Visual Studio **as administrator** to debug sensors.

### Project structure

```
PCUS/
├─ build.bat                 Builds dist\PCUS.exe and dist\PCUS-Setup.exe
├─ installer/PCUS.iss        Installer script (Inno Setup)
├─ setup-login.bat           Saves the Google/GitHub sign-in ids (see docs/LOGIN_SETUP.md)
├─ drivers.json              Latest driver versions list (read by the app online)
├─ PCUS.sln
├─ tests/PCUS.Tests/         Cross-platform self-test (dotnet run)
└─ src/PCUS/
   ├─ Core/                  Settings, localization (EN/TR), logging, formatting
   ├─ Models/                Static hardware info and live sensor snapshots
   ├─ Services/              LibreHardwareMonitor loop, WMI/CIM, tray, autostart,
   │                         PawnIO installer, hardware database, cooler detection
   ├─ ViewModels/            One view model per page/card (no WPF dependency)
   ├─ Views/                 Dashboard, cards and detail pages (XAML)
   ├─ Controls/              Lightweight self-drawn controls: gauges, charts,
   │                         GPU and motherboard illustrations, icons
   ├─ Themes/                Colors, icons, styles
   └─ Assets/                Logo and icon
```

### Data sources

| Data | Source |
|---|---|
| Temperatures, clocks, power, voltages, fans, GPU, SMART | [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) |
| CPU, memory modules, disks, partitions, motherboard, BIOS, slots | Windows WMI / CIM |
| Disk power-on hours, wear, errors | `MSFT_StorageReliabilityCounter` |
| UEFI, Secure Boot, TPM, virtualization | Windows API, registry, `Win32_Tpm` |
| Memory usage | `GlobalMemoryStatusEx` |
| CPU temperature fallbacks | Motherboard sensor, HWiNFO / AIDA64 / Core Temp shared memory, LibreHardwareMonitor WMI, ACPI thermal zone |
| Latest NVIDIA driver | NVIDIA's driver lookup service |
| Latest AMD / Intel drivers | [`drivers.json`](drivers.json) in this repository |

Settings and logs are stored in `%AppData%\PCUS`.

## Contributing

Found a bug or have an idea? Open an [issue](../../issues). Pull requests are welcome. When reporting a bug, attaching `%AppData%\PCUS\logs\pcus.log` helps a lot.

## Third-party software

- **[LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** — Mozilla Public License 2.0.
- **[PawnIO](https://github.com/namazso/PawnIO)** — kernel driver used for low-level sensor access. Its unmodified installer is embedded in release builds. PawnIO is licensed under the GNU GPL v2 with a special exception for independent modules that communicate with it solely through the device IO control interface, which is how PCUS (via LibreHardwareMonitor) uses it. Source code: [github.com/namazso/PawnIO](https://github.com/namazso/PawnIO).

## License

PCUS is released under the [MIT License](LICENSE).

## Support

PCUS is free and open source. If it's useful to you, you can support its development:

<a href="https://buymeacoffee.com/snmustafa"><img src="https://img.shields.io/badge/Buy%20me%20a%20coffee-FFDD00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Buy me a coffee" /></a>

## Author

**Mustafa** — I built PCUS so you can see your computer's pulse at a glance, and I keep working on new projects.

- GitHub: [@snmustafa](https://github.com/snmustafa)
- Instagram: [@snmustafa01](https://instagram.com/snmustafa01)
- Have a project idea? Let's build it together: **mustafagehan01@gmail.com**
