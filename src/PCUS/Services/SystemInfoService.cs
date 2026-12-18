using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text.RegularExpressions;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.Services;

/// <summary>
/// Reads static hardware information through Windows WMI / CIM.
/// Every query has its own try/catch: if one query fails, only that field stays empty.
/// </summary>
public static class SystemInfoService
{
    private const string StorageNamespace = @"root\Microsoft\Windows\Storage";

    public static StaticSystemInfo Read()
    {
        return new StaticSystemInfo(
            Cpu: ReadCpu(),
            Gpus: ReadGpus(),
            Memory: ReadMemory(),
            Disks: ReadDisks(),
            Board: ReadBoard(),
            CoolerUsbDevices: CoolerDetector.FindUsbCoolers(QueryStrings("SELECT Name FROM Win32_PnPEntity", "Name")),
            MachineName: Environment.MachineName,
            OsName: QueryStrings("SELECT Caption FROM Win32_OperatingSystem", "Caption").FirstOrDefault(),
            Os: ReadOs());
    }

    private static OsDetails? ReadOs()
    {
        foreach (var o in Query("SELECT Caption, Version, BuildNumber, OSArchitecture, InstallDate, LastBootUpTime FROM Win32_OperatingSystem"))
        {
            string? display = null;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                display = key?.GetValue("DisplayVersion") as string;
                if (key?.GetValue("UBR") is int ubr && Str(o, "BuildNumber") is { } b) display = (display is null ? "" : display + " · ") + $"Build {b}.{ubr}";
            }
            catch { /* not readable */ }
            return new OsDetails(Str(o, "Caption"), Str(o, "Version"), display, Str(o, "BuildNumber"), Str(o, "OSArchitecture"),
                Date(Str(o, "InstallDate")), Date(Str(o, "LastBootUpTime")));
        }
        return null;
    }

    private static DateTime? Date(string? cim)
    {
        if (cim is null) return null;
        try { return ManagementDateTimeConverter.ToDateTime(cim); } catch { return null; }
    }

    /// <summary>
    /// Connected USB devices (names). Sub-interfaces of composite devices (&amp;MI_) and root hubs are not counted.
    /// Note: Windows doesn't reliably report which physical motherboard port a device is plugged into.
    /// </summary>
    public static IReadOnlyList<string> ReadUsbDevices()
    {
        var list = new List<string>();
        foreach (var o in Query(@"SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\VID%'"))
        {
            var id = Str(o, "PNPDeviceID") ?? "";
            if (id.Contains("&MI_", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(Str(o, "Name") ?? id);
        }
        return list;
    }

    // ── Processor ───────────────────────────────────────────────────────────

    private static CpuInfo ReadCpu()
    {
        foreach (var o in Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation, L2CacheSize, L3CacheSize FROM Win32_Processor"))
        {
            var socket = Str(o, "SocketDesignation");
            // Some BIOSes write meaningless labels like "CPU 1" or "U3E1" instead of the socket; we don't show those.
            if (socket is not null && Regex.IsMatch(socket, @"^(CPU\s*\d*|SOCKET\s*\d+|U3E1|P\d|Proc\s*\d*)$", RegexOptions.IgnoreCase))
                socket = null;
            var cpuName = CleanCpuName(Str(o, "Name"));
            socket ??= HardwareDatabase.LookupSocket(cpuName);

            return new CpuInfo(
                Name: cpuName,
                Manufacturer: Str(o, "Manufacturer"),
                Cores: Int(o, "NumberOfCores"),
                Threads: Int(o, "NumberOfLogicalProcessors"),
                BaseClockMhz: Int(o, "MaxClockSpeed") is int mhz and > 0 ? mhz : null,
                Socket: socket,
                L2CacheKb: Int(o, "L2CacheSize") is int l2 and > 0 ? l2 : null,
                L3CacheKb: Int(o, "L3CacheSize") is int l3 and > 0 ? l3 : null,
                L1CacheKb: ReadL1CacheKb());
        }
        return new CpuInfo(null, null, null, null, null, null, null, null);
    }

    /// <summary>L1 cache isn't in Win32_Processor; it's summed from Win32_CacheMemory (Level 3 = primary cache).</summary>
    private static int? ReadL1CacheKb()
    {
        int total = 0;
        foreach (var o in Query("SELECT Level, Purpose, InstalledSize FROM Win32_CacheMemory"))
        {
            var purpose = Str(o, "Purpose") ?? "";
            bool isL1 = Int(o, "Level") == 3 || purpose.Contains("L1", StringComparison.OrdinalIgnoreCase);
            if (isL1 && Int(o, "InstalledSize") is int kb and > 0) total += kb;
        }
        return total > 0 ? total : null;
    }

    private static string? CleanCpuName(string? name)
        => name is null ? null : Regex.Replace(name, @"\s+", " ").Trim();

    // ── Graphics card ───────────────────────────────────────────────────────

    private static IReadOnlyList<GpuInfo> ReadGpus()
    {
        var list = new List<GpuInfo>();
        foreach (var o in Query("SELECT Name, PNPDeviceID, DriverVersion FROM Win32_VideoController"))
        {
            var pnp = Str(o, "PNPDeviceID");
            // Skip virtual/remote desktop adapters
            if (pnp is null || !pnp.StartsWith("PCI", StringComparison.OrdinalIgnoreCase)) continue;
            var (partner, isReference) = GpuBoardInfo.PartnerFromPnpId(pnp);
            list.Add(new GpuInfo(Str(o, "Name"), pnp, Str(o, "DriverVersion"), partner, isReference));
        }
        return list;
    }

    // ── Memory ──────────────────────────────────────────────────────────────

    private static MemoryInfo ReadMemory()
    {
        var modules = new List<MemoryModule>();
        foreach (var o in Query("SELECT Manufacturer, PartNumber, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, DeviceLocator, BankLabel FROM Win32_PhysicalMemory"))
        {
            var configured = Int(o, "ConfiguredClockSpeed");
            var speed = configured is > 0 ? configured : Int(o, "Speed");
            modules.Add(new MemoryModule(
                Manufacturer: MemoryVendors.Resolve(Str(o, "Manufacturer")),
                PartNumber: Str(o, "PartNumber"),
                CapacityBytes: Dbl(o, "Capacity"),
                SpeedMts: speed is > 0 ? speed : null,
                Type: MemoryTypeName(Int(o, "SMBIOSMemoryType")),
                Slot: Str(o, "DeviceLocator") ?? Str(o, "BankLabel")));
        }

        int? slots = null;
        foreach (var o in Query("SELECT MemoryDevices, Use FROM Win32_PhysicalMemoryArray"))
        {
            // Use = 3: system memory
            if (Int(o, "Use") is int use && use != 3) continue;
            if (Int(o, "MemoryDevices") is int n and > 0) slots = (slots ?? 0) + n;
        }
        // If fewer slots are reported than installed modules, the value is wrong
        if (slots is not null && slots < modules.Count) slots = null;

        return new MemoryInfo(modules, slots);
    }

    /// <summary>SMBIOS memory type codes (DMTF SMBIOS specification, Table 76).</summary>
    private static string? MemoryTypeName(int? code) => code switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        27 => "LPDDR",
        28 => "LPDDR2",
        29 => "LPDDR3",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => null,
    };

    // ── Storage ─────────────────────────────────────────────────────────────

    private static IReadOnlyList<DiskInfo> ReadDisks()
    {
        // Disk number → drive letters and all partitions
        var letters = new Dictionary<int, List<char>>();
        var partitions = new Dictionary<int, List<PartitionInfo>>();
        foreach (var o in Query("SELECT DiskNumber, DriveLetter, Size, GptType FROM MSFT_Partition", StorageNamespace))
        {
            if (Int(o, "DiskNumber") is not int disk) continue;
            char letter = '\0';
            try { letter = Convert.ToChar(o["DriveLetter"]); } catch { /* partition without a letter */ }
            bool hasLetter = char.IsLetter(letter);
            if (!partitions.TryGetValue(disk, out var parts)) partitions[disk] = parts = new List<PartitionInfo>();
            parts.Add(new PartitionInfo(hasLetter ? char.ToUpperInvariant(letter) : null, Dbl(o, "Size"),
                hasLetter ? null : PartitionKind(Str(o, "GptType"))));
            if (!hasLetter) continue;
            if (!letters.TryGetValue(disk, out var l)) letters[disk] = l = new List<char>();
            l.Add(char.ToUpperInvariant(letter));
        }

        // SMART-based reliability counters (require administrator rights)
        var reliability = new Dictionary<int, DiskReliability>();
        foreach (var o in Query("SELECT DeviceId, PowerOnHours, ReadErrorsTotal, WriteErrorsTotal, Wear, StartStopCycleCount FROM MSFT_StorageReliabilityCounter", StorageNamespace))
        {
            if (!int.TryParse(Str(o, "DeviceId"), out var n)) continue;
            reliability[n] = new DiskReliability(Dbl(o, "PowerOnHours"), Dbl(o, "ReadErrorsTotal"), Dbl(o, "WriteErrorsTotal"),
                Dbl(o, "Wear"), Dbl(o, "StartStopCycleCount"));
        }

        var disks = new List<DiskInfo>();
        foreach (var o in Query("SELECT DeviceId, FriendlyName, Model, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk", StorageNamespace))
        {
            if (!int.TryParse(Str(o, "DeviceId"), out var number)) continue;
            var media = Int(o, "MediaType") switch { 3 => DiskMedia.Hdd, 4 => DiskMedia.Ssd, _ => DiskMedia.Unknown };
            var bus = BusName(Int(o, "BusType"));
            // NVMe is always SSD; MediaType is sometimes "unspecified"
            if (media == DiskMedia.Unknown && bus == "NVMe") media = DiskMedia.Ssd;

            disks.Add(new DiskInfo(
                Number: number,
                Model: Str(o, "FriendlyName") ?? Str(o, "Model"),
                Media: media,
                Bus: bus,
                SizeBytes: Dbl(o, "Size"),
                HealthStatus: Int(o, "HealthStatus") switch { 0 => "Healthy", 1 => "Warning", 2 => "Unhealthy", _ => null },
                DriveLetters: letters.TryGetValue(number, out var l) ? l.OrderBy(c => c).ToList() : Array.Empty<char>(),
                Partitions: partitions.TryGetValue(number, out var p) ? p : Array.Empty<PartitionInfo>(),
                Reliability: reliability.TryGetValue(number, out var r) ? r : null));
        }

        // System disk first, then by letter, disks without letters last
        return disks
            .OrderBy(d => d.DriveLetters.Count == 0 ? 1 : 0)
            .ThenBy(d => d.DriveLetters.Count == 0 ? '~' : d.DriveLetters[0])
            .ThenBy(d => d.Number)
            .ToList();
    }

    private static string PartitionKind(string? gptType) => gptType?.ToLowerInvariant() switch
    {
        "{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}" => "efi",
        "{de94bba4-06d1-4d40-a16a-bfd50179d6ac}" => "recovery",
        "{e3c9e316-0b5c-4db8-817d-f92df00215ae}" => "msr",
        _ => "other",
    };

    private static string? BusName(int? code) => code switch
    {
        1 => "SCSI",
        3 => "ATA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        15 => "Virtual",
        17 => "NVMe",
        _ => null,
    };

    // ── Motherboard ─────────────────────────────────────────────────────────

    private static BoardInfo ReadBoard()
    {
        string? manufacturer = null, product = null;
        foreach (var o in Query("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
        {
            manufacturer = Str(o, "Manufacturer");
            product = Str(o, "Product");
        }

        string? biosVendor = null, biosVersion = null;
        DateTime? biosDate = null;
        foreach (var o in Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
        {
            biosVendor = Str(o, "Manufacturer");
            biosVersion = Str(o, "SMBIOSBIOSVersion");
            var raw = Str(o, "ReleaseDate");
            if (raw is not null)
            {
                try { biosDate = ManagementDateTimeConverter.ToDateTime(raw).Date; } catch { /* invalid date */ }
            }
        }

        var (chipset, source) = DetectChipset(product);

        // Expansion slots (SMBIOS)
        var slots = new List<SlotInfo>();
        foreach (var o in Query("SELECT SlotDesignation, CurrentUsage FROM Win32_SystemSlot"))
        {
            var name = Str(o, "SlotDesignation");
            if (name is null) continue;
            bool? inUse = Int(o, "CurrentUsage") switch { 3 => false, 4 => true, _ => null };
            slots.Add(new SlotInfo(name, inUse));
        }

        // Internal SATA / M.2 connectors (SMBIOS port list; vendors don't always fill it in)
        var ports = Query("SELECT InternalReferenceDesignator FROM Win32_PortConnector")
            .Select(o => Str(o, "InternalReferenceDesignator"))
            .Where(n => n is not null && Regex.IsMatch(n, @"SATA|M\.?2|NVME", RegexOptions.IgnoreCase))
            .Select(n => n!)
            .Distinct()
            .ToList();

        // Number of USB ports defined in SMBIOS (PortType 16 = USB). null if the vendor didn't fill it in.
        int usb = Query("SELECT PortType, ExternalReferenceDesignator, InternalReferenceDesignator FROM Win32_PortConnector")
            .Count(o => Int(o, "PortType") == 16
                        || (Str(o, "ExternalReferenceDesignator") ?? "").Contains("USB", StringComparison.OrdinalIgnoreCase));

        return new BoardInfo(BoardVendors.Clean(manufacturer), product, chipset, source, biosVendor, biosVersion, biosDate,
            slots, ports, ReadFirmware(), usb > 0 ? usb : null);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFirmwareType(out int firmwareType);

    private static FirmwareInfo ReadFirmware()
    {
        bool? uefi = null;
        try { if (GetFirmwareType(out var t)) uefi = t == 2; } catch { /* older Windows */ }

        bool? secureBoot = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            if (key?.GetValue("UEFISecureBootEnabled") is int v) secureBoot = v == 1;
            else if (uefi == false) secureBoot = false;
        }
        catch { /* not readable */ }

        string? tpm = null;
        foreach (var o in Query("SELECT SpecVersion, IsEnabled_InitialValue FROM Win32_Tpm", @"root\cimv2\Security\MicrosoftTpm"))
        {
            var spec = Str(o, "SpecVersion");
            if (spec is not null) tpm = spec.Split(',')[0].Trim();
        }

        bool? virt = null;
        foreach (var o in Query("SELECT VirtualizationFirmwareEnabled FROM Win32_Processor"))
            try { if (o["VirtualizationFirmwareEnabled"] is bool b) virt = b; } catch { /* not available */ }

        bool hypervisor = false;
        foreach (var o in Query("SELECT HypervisorPresent FROM Win32_ComputerSystem"))
            try { hypervisor = o["HypervisorPresent"] is bool h && h; } catch { /* not available */ }

        // While Hyper-V/WSL runs, Windows reports virtualization as "off"; it's actually enabled
        if (hypervisor) virt = true;
        return new FirmwareInfo(uefi, secureBoot, tpm, virt, hypervisor);
    }

    private static (string? Chipset, string? Source) DetectChipset(string? product)
    {
        // 1) Intel: chipset driver name, e.g. "Intel(R) Z790 Chipset LPC/eSPI Controller - 7A04"
        foreach (var name in QueryStrings("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%LPC%' OR Name LIKE '%Chipset%'", "Name"))
        {
            var m = Regex.Match(name, @"Intel\(R\).*?\b([BHQWXZ]\d{2,3})\b");
            if (m.Success) return ("Intel " + m.Groups[1].Value, "driver");
        }

        // 2) Chipset code in the motherboard model name, e.g. "ROG STRIX B550-F GAMING" → B550
        if (product is not null)
        {
            var m = Regex.Match(product.ToUpperInvariant(), @"(?<![A-Z0-9])([ABHQWXZ]\d{2,3})(E)?M?(?![0-9])");
            if (m.Success)
            {
                var code = m.Groups[1].Value + m.Groups[2].Value;
                return (code, "model");
            }
        }
        return (null, null);
    }

    // ── WMI helpers ─────────────────────────────────────────────────────────

    internal static IEnumerable<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        var results = new List<ManagementBaseObject>();
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            // Queries can hang on systems with a corrupt WMI repository: set a time limit
            searcher.Options.Timeout = TimeSpan.FromSeconds(15);
            foreach (var o in searcher.Get()) results.Add(o);
        }
        catch (Exception ex)
        {
            // Returns an empty list if the query is unsupported, timed out or access was denied.
            Log.Warn($"WMI query failed ({scope}): {wql} → {ex.Message}");
        }
        return results;
    }

    internal static List<string> QueryStrings(string wql, string property, string scope = @"root\cimv2")
        => Query(wql, scope).Select(o => Str(o, property)).Where(s => s is not null).Select(s => s!).ToList();

    internal static string? Str(ManagementBaseObject o, string prop)
    {
        try
        {
            var s = o[prop]?.ToString()?.Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        catch { return null; }
    }

    internal static int? Int(ManagementBaseObject o, string prop)
    {
        try { return o[prop] is { } v ? Convert.ToInt32(v) : null; }
        catch { return null; }
    }

    internal static double? Dbl(ManagementBaseObject o, string prop)
    {
        try { return o[prop] is { } v ? Convert.ToDouble(v) : null; }
        catch { return null; }
    }
}

/// <summary>Converts JEDEC manufacturer codes and common spellings to a readable brand name.</summary>
internal static class MemoryVendors
{
    private static readonly Dictionary<string, string> Jedec = new(StringComparer.OrdinalIgnoreCase)
    {
        ["80CE"] = "Samsung", ["CE00"] = "Samsung",
        ["80AD"] = "SK hynix", ["AD00"] = "SK hynix",
        ["802C"] = "Micron", ["2C00"] = "Micron",
        ["859B"] = "Crucial", ["9B85"] = "Crucial",
        ["04CD"] = "G.Skill", ["CD04"] = "G.Skill",
        ["029E"] = "Corsair", ["9E02"] = "Corsair",
        ["0198"] = "Kingston", ["9801"] = "Kingston",
        ["04CB"] = "ADATA", ["CB04"] = "ADATA",
        ["04EF"] = "TeamGroup", ["EF04"] = "TeamGroup",
        ["8551"] = "Qimonda",
    };

    public static string? Resolve(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || s.Trim('0').Length == 0) return null;

        // Hex codes like "80AD000080AD" or "00CE00000000"
        if (Regex.IsMatch(s, "^[0-9A-Fa-f]+$"))
        {
            for (int i = 0; i + 4 <= s.Length; i += 2)
                if (Jedec.TryGetValue(s.Substring(i, 4), out var name)) return name;
            return null; // unresolved code: don't show a made-up brand
        }
        return s;
    }
}

internal static class BoardVendors
{
    public static string? Clean(string? raw)
    {
        if (raw is null) return null;
        var s = raw.Trim();
        if (s.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase)) return "ASUS";
        if (s.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase)) return "MSI";
        if (s.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase)) return "GIGABYTE";
        if (s.Contains("ASRock", StringComparison.OrdinalIgnoreCase)) return "ASRock";
        if (s.Equals("To Be Filled By O.E.M.", StringComparison.OrdinalIgnoreCase) || s.Equals("Default string", StringComparison.OrdinalIgnoreCase)) return null;
        return s;
    }
}
