namespace Pcus.Models;

// ─────────────────────────────────────────────────────────────────────────────
//  Static information (WMI / CIM). Read once at startup.
//  Every field that can't be read is null; the UI shows null as "Not available".
// ─────────────────────────────────────────────────────────────────────────────

public sealed record StaticSystemInfo(
    CpuInfo Cpu,
    IReadOnlyList<GpuInfo> Gpus,
    MemoryInfo Memory,
    IReadOnlyList<DiskInfo> Disks,
    BoardInfo Board,
    IReadOnlyList<string> CoolerUsbDevices,
    string MachineName,
    string? OsName,
    OsDetails? Os = null);

// Operating system details (System page).
public sealed record OsDetails(string? Caption, string? Version, string? DisplayVersion, string? Build, string? Architecture,
    DateTime? InstallDate, DateTime? LastBoot);

public sealed record CpuInfo(
    string? Name,
    string? Manufacturer,
    int? Cores,
    int? Threads,
    double? BaseClockMhz,
    string? Socket,
    int? L2CacheKb,
    int? L3CacheKb,
    int? L1CacheKb = null);

public sealed record GpuInfo(
    string? Name,
    string? PnpDeviceId,
    string? DriverVersion,
    // Board partner (from the PCI subsystem ID, e.g. ASUS, MSI). null if unknown.
    string? BoardPartner,
    bool IsReferenceDesign);

public sealed record MemoryModule(
    string? Manufacturer,
    string? PartNumber,
    double? CapacityBytes,
    int? SpeedMts,
    string? Type,
    string? Slot);

public sealed record MemoryInfo(
    IReadOnlyList<MemoryModule> Modules,
    int? SlotCount)
{
    public string? Type => Modules.Select(m => m.Type).FirstOrDefault(t => t is not null);
    public int? SpeedMts => Modules.Select(m => m.SpeedMts).Where(s => s > 0).DefaultIfEmpty().Min() is int v and > 0 ? v : null;
}

public enum DiskMedia { Unknown, Ssd, Hdd }

public sealed record DiskInfo(
    int Number,
    string? Model,
    DiskMedia Media,
    string? Bus,
    double? SizeBytes,
    // Health status code from the Windows Storage subsystem: "Healthy" / "Warning" / "Unhealthy" (translated in the UI).
    string? HealthStatus,
    IReadOnlyList<char> DriveLetters,
    IReadOnlyList<PartitionInfo>? Partitions = null,
    DiskReliability? Reliability = null);

// Disk partition. Kind: "efi", "recovery", "msr" or "other" for partitions without a letter.
public sealed record PartitionInfo(char? Letter, double? SizeBytes, string? Kind);

// SMART-based reliability counters from the Windows Storage subsystem (MSFT_StorageReliabilityCounter).
public sealed record DiskReliability(double? PowerOnHours, double? ReadErrors, double? WriteErrors, double? WearPercent, double? StartStopCycles);

public sealed record BoardInfo(
    string? Manufacturer,
    string? Product,
    string? Chipset,
    // Source code of the chipset info: "driver" (chipset driver) or "model" (motherboard model name).
    string? ChipsetSource,
    string? BiosVendor,
    string? BiosVersion,
    DateTime? BiosDate,
    IReadOnlyList<SlotInfo>? Slots = null,
    IReadOnlyList<string>? StoragePorts = null,
    FirmwareInfo? Firmware = null,
    int? UsbPortCount = null);

// Expansion slot from SMBIOS (PCIe etc.). InUse: null = unknown.
public sealed record SlotInfo(string Name, bool? InUse);

// Supported platform technologies. null = couldn't be read.
public sealed record FirmwareInfo(bool? Uefi, bool? SecureBoot, string? TpmVersion, bool? Virtualization, bool HypervisorRunning);

// ─────────────────────────────────────────────────────────────────────────────
//  Live sensor data (LibreHardwareMonitor). A new snapshot on every refresh.
// ─────────────────────────────────────────────────────────────────────────────

public sealed record NamedValue(string Name, double Value);

public sealed record SensorSnapshot(
    DateTime Time,
    CpuSensors? Cpu,
    IReadOnlyList<GpuSensors> Gpus,
    MemorySensors Memory,
    IReadOnlyList<StorageSensors> Storage,
    BoardSensors Board,
    IReadOnlyList<CoolerDevice> Coolers,
    bool DriverLoaded,
    IReadOnlyList<string>? UsbDevices = null);

public sealed record CpuSensors(
    string Name,
    double? Load,
    double? Temperature,
    double? ClockMhz,
    double? MaxCoreClockMhz,
    double? PowerW,
    double? CoreVoltage,
    IReadOnlyList<NamedValue> CoreLoads,
    IReadOnlyList<NamedValue> CoreTemps,
    IReadOnlyList<CpuCore> Cores,
    // Where the temperature came from: "cpu" (processor's own sensor via PawnIO), "board" (motherboard sensor chip),
    // or a backup source ("hwinfo", "aida64", "coretemp", "lhm_wmi", "ohm_wmi", "acpi"). null = no temperature.
    string? TemperatureSource = null);

// Current values of a single physical core (null if not readable).
public sealed record CpuCore(int Index, double? Load, double? ClockMhz, double? Temperature);

public sealed record GpuSensors(
    string Name,
    string Vendor,
    bool IsIntegrated,
    double? Temperature,
    double? HotSpot,
    double? Load,
    double? CoreClockMhz,
    double? MemoryClockMhz,
    double? PowerW,
    double? VramUsedMb,
    double? VramTotalMb,
    // Every fan sensor the card reports (RPM).
    IReadOnlyList<double> FanRpms,
    double? FanPercent,
    double? CoreVoltage = null,
    IReadOnlyList<NamedValue>? Fans = null);

public sealed record MemorySensors(
    double? TotalBytes,
    double? AvailableBytes,
    double? Load,
    double? CommitTotalBytes = null,
    double? CommitAvailableBytes = null);

// Raw reading of a sensor (for detail tables). Type: LibreHardwareMonitor sensor type name.
public sealed record SensorReading(string Name, string Type, double Value);

public sealed record StorageSensors(
    string Name,
    string Identifier,
    double? Temperature,
    // Remaining life (%). From the SMART / NVMe health log; null if not readable.
    double? HealthPercent,
    double? ReadBytesPerSec,
    double? WriteBytesPerSec,
    IReadOnlyList<SensorReading>? All = null);

public sealed record BoardSensors(
    string? SuperIoName,
    IReadOnlyList<NamedValue> Temperatures,
    IReadOnlyList<NamedValue> Fans,
    IReadOnlyList<NamedValue> Pumps,
    IReadOnlyList<NamedValue>? Voltages = null,
    IReadOnlyList<NamedValue>? Controls = null);

/// <summary>Cooling device recognized directly by LibreHardwareMonitor (e.g. NZXT Kraken).</summary>
public sealed record CoolerDevice(string Name, IReadOnlyList<NamedValue> Fans, IReadOnlyList<NamedValue> Pumps, double? LiquidTemp);
