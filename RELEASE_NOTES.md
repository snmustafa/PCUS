## PCUS — PC Control Center v0.5.0 (first public release)

**Download `PCUS.exe` below and run it.** Everything is inside a single exe; .NET does not need to be installed.
Windows will ask for administrator permission (needed for CPU temperature, SMART and motherboard sensors).

### What's inside
- Live dashboard: CPU, GPU, RAM, storage and motherboard cards — click a card to open its detail page
- Detail pages for processor, graphics card, memory, storage, motherboard, cooling & fans and system
- 5-minute history charts, per-core values, every fan's RPM, SMART data, connected USB devices
- System tray icon with CPU/GPU temperature & usage and RAM on hover
- Starts with Windows, high-temperature notifications, adjustable limits and refresh rate
- English / Türkçe
- Lightweight: the interface is unloaded while PCUS sits in the tray
- No telemetry, no network access

### Notes
- The exe is not code-signed yet. If SmartScreen warns you, click **More info → Run anyway**.
- On first launch PCUS silently installs the PawnIO sensor driver if needed.
- Requires Windows 10/11 64-bit.

