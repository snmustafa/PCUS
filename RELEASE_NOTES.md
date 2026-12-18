## PCUS — PC Control Center v0.5.1

**Download `PCUS.exe` below and run it.** Everything is inside a single exe; .NET does not need to be installed.
Windows will ask for administrator permission (needed for CPU temperature, SMART and motherboard sensors).

### Fixes
- **AMD processors:** CPU temperature no longer shows 0 °C. Unreadable values are now treated as missing, so PCUS installs the PawnIO sensor driver when needed and falls back to the motherboard's CPU sensor.
- **Intel 12th–14th gen and Core Ultra (hybrid) processors:** CPU frequency, highest clock and per-core clock/temperature are now shown (P-Core / E-Core sensors).
- **Memory:** channel mode (single / dual) is now detected for slot names like `DDR4-A1`.
- **SATA SSDs:** health is read from the drive's "Life" value when available.
- **Processor socket:** shown for common desktop CPUs (AM4, AM5, LGA1200, LGA1700, LGA1851) when the BIOS doesn't report it.

### Notes
- The exe is not code-signed yet. If SmartScreen warns you, click **More info → Run anyway**.
- On first launch PCUS silently installs the PawnIO sensor driver if needed.
- Requires Windows 10/11 64-bit.
