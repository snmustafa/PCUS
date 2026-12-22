## PCUS — PC Control Center v0.6.1

**Download `PCUS-Setup.exe` below and run it.** PCUS is installed to Program Files, gets Start menu/desktop shortcuts and appears in *Apps & features* with an uninstaller. .NET does not need to be installed.
Prefer no installation? Download the portable `PCUS.exe` instead.
Windows will ask for administrator permission (needed for CPU temperature, SMART and motherboard sensors).

### New in v0.6.1
- **Installer:** `PCUS-Setup.exe` installs PCUS to Program Files, so it stays after a restart, starts with Windows, has Start menu/desktop shortcuts and can be uninstalled from *Apps & features* / Control Panel.

### Included from v0.6.0
- **Drivers page:** checks only graphics card and processor/chipset drivers (NVIDIA, AMD, Intel). Shows the installed version, the latest version, whether it is up to date, outdated or missing, and the official download link.
- **Live usage overlay (on by default):** a tiny, semi-transparent, always-on-top line in a screen corner, e.g. `CPU 55°C · 5%  |  GPU 48°C · 12%  |  RAM 42%`. Mouse clicks pass through it. Choose the values, corner, opacity and size in Settings, or turn it off there or from the tray menu.
- **Sign in with Google or GitHub** to back up and restore your settings (Google Drive app folder or a secret GitHub Gist), with optional automatic backup.

### CPU temperature
- PCUS now checks whether the PawnIO sensor driver is really working (installed, service running, device reachable) instead of only checking that it is installed, and repairs it automatically.
- If the CPU's own sensor still can't be read, PCUS falls back to the motherboard's CPU sensor, then to HWiNFO, AIDA64, Core Temp or LibreHardwareMonitor if one of them is running, then to the ACPI thermal zone. The Processor page shows which source is used.
- Clear messages when Windows *Memory integrity* or another program blocks the driver.

### Fixes and performance
- GPU temperatures of 0 °C or impossible values are ignored.
- Hard drives (HDD) are queried once a minute so they are not kept awake; a laptop's discrete GPU is polled less often on battery.
- CPU usage has a Windows fallback if the sensor library can't read it.

### Notes
- The exe is not code-signed yet. If SmartScreen warns you, click **More info → Run anyway**.
- Requires Windows 10/11 64-bit.
- The overlay is not drawn over games running in *exclusive* fullscreen; use borderless/windowed fullscreen.
