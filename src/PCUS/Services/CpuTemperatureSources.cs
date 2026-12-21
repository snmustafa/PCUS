using System.IO;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using Pcus.Core;

namespace Pcus.Services;

/// <summary>
/// Backup sources for the CPU temperature, used only when LibreHardwareMonitor (PawnIO) and the motherboard
/// sensor chip report nothing. Every source here is a real measurement; none of them is estimated by PCUS.
///
/// Order (most accurate first):
///  1. HWiNFO shared memory      (if HWiNFO is running with "Shared Memory Support")
///  2. AIDA64 shared memory      (if AIDA64 is running with "Enable shared memory")
///  3. Core Temp shared memory   (if Core Temp is running)
///  4. LibreHardwareMonitor / OpenHardwareMonitor WMI (if their desktop app is running)
///  5. ACPI thermal zone (WMI)   (firmware value; on many desktops it is a fixed or board-level value, so it is
///                                 only used when it looks real and is labelled as approximate)
///
/// Source keys returned: "hwinfo", "aida64", "coretemp", "lhm_wmi", "ohm_wmi", "acpi".
/// </summary>
public sealed class CpuTemperatureSources
{
    private string? _lastSource;

    // WMI sources are comparatively expensive: they are queried at most every few seconds and cached.
    private DateTime _wmiNextCheck = DateTime.MinValue;
    private (double Value, string Source)? _wmiCached;
    private DateTime _acpiNextCheck = DateTime.MinValue;
    private double? _acpiCached;
    private double? _acpiFirst;
    private DateTime _acpiFirstTime;
    private bool _acpiStatic;
    private bool _acpiUnavailable;
    private bool _lhmWmiUnavailable;
    private DateTime _lhmWmiRetry = DateTime.MinValue;

    public bool TryRead(out double value, out string source)
    {
        // The source that worked last time is tried first (the others are cheap, but this keeps it stable)
        if (_lastSource is not null && TryOne(_lastSource, out value))
        {
            source = _lastSource;
            return true;
        }

        foreach (var key in Order)
        {
            if (key == _lastSource) continue;
            if (TryOne(key, out value))
            {
                if (_lastSource != key) Log.Info($"CPU temperature backup source: {key}");
                _lastSource = key;
                source = key;
                return true;
            }
        }

        _lastSource = null;
        value = 0;
        source = "";
        return false;
    }

    private static readonly string[] Order = { "hwinfo", "aida64", "coretemp", "wmi", "acpi" };

    private bool TryOne(string key, out double value)
    {
        double? v = null;
        try
        {
            v = key switch
            {
                "hwinfo" => ReadHwInfo(),
                "aida64" => ReadAida64(),
                "coretemp" => ReadCoreTemp(),
                "wmi" or "lhm_wmi" or "ohm_wmi" => ReadMonitorWmi(),
                "acpi" => ReadAcpi(),
                _ => null,
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"CPU temperature source {key} failed: {ex.Message}");
        }

        if (v is double d && IsPlausible(d))
        {
            value = d;
            return true;
        }
        value = 0;
        return false;
    }

    public static bool IsPlausible(double v) => v is > 1 and < 125;

    // ── 1. HWiNFO ───────────────────────────────────────────────────────────
    // Documented layout of HWiNFO's shared memory ("HWiNFO_SENSORS_SHARED_MEM2", packed to 1 byte).

    private const uint HwInfoSignatureActive = 0x53695748; // "HWiS"

    private static readonly string[] HwInfoLabels =
    {
        "CPU (Tctl/Tdie)", "CPU (Tdie)", "CPU (Tctl)", "CPU Package", "CPU Die (average)", "Core Max", "CPU (Average)",
    };

    private static double? ReadHwInfo()
    {
        MemoryMappedFile? mmf = null;
        foreach (var name in new[] { @"Global\HWiNFO_SENS_SM2", "HWiNFO_SENS_SM2" })
        {
            try { mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read); break; }
            catch (FileNotFoundException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (mmf is null) return null;

        using (mmf)
        using (var view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        {
            if (view.Capacity < 48 || view.ReadUInt32(0) != HwInfoSignatureActive) return null;
            uint readingOffset = view.ReadUInt32(32);
            uint readingSize = view.ReadUInt32(36);
            uint readingCount = view.ReadUInt32(40);
            if (readingSize < 316 || readingCount == 0 || readingCount > 20000) return null;

            var best = new double?[HwInfoLabels.Length];
            var label = new byte[128];
            var unit = new byte[16];
            for (uint i = 0; i < readingCount; i++)
            {
                long pos = readingOffset + (long)i * readingSize;
                if (pos + 316 > view.Capacity) break;
                if (view.ReadUInt32(pos) != 1) continue; // 1 = temperature
                view.ReadArray(pos + 12, label, 0, 128);
                string text = CString(label);
                int idx = Array.FindIndex(HwInfoLabels, l => l.Equals(text, StringComparison.OrdinalIgnoreCase));
                if (idx < 0 || best[idx] is not null) continue;
                double v = view.ReadDouble(pos + 284);
                view.ReadArray(pos + 268, unit, 0, 16);
                if (CString(unit).Contains('F')) v = (v - 32) * 5 / 9;
                best[idx] = v;
            }
            return best.FirstOrDefault(v => v is double d && IsPlausible(d));
        }
    }

    // ── 2. AIDA64 ───────────────────────────────────────────────────────────
    // AIDA64 publishes an XML-like text: <temp><id>TCPUPKG</id><label>CPU Package</label><value>45</value></temp>

    private static readonly Regex AidaTemp = new(@"<temp><id>([^<]*)</id><label>[^<]*</label><value>([^<]*)</value></temp>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static double? ReadAida64()
    {
        MemoryMappedFile mmf;
        try { mmf = MemoryMappedFile.OpenExisting("AIDA64_SensorValues", MemoryMappedFileRights.Read); }
        catch (FileNotFoundException) { return null; }

        using (mmf)
        using (var stream = mmf.CreateViewStream(0, 0, MemoryMappedFileAccess.Read))
        {
            var buffer = new byte[Math.Min(stream.Length, 256 * 1024)];
            int read = stream.Read(buffer, 0, buffer.Length);
            string text = Encoding.ASCII.GetString(buffer, 0, read);
            int end = text.IndexOf('\0');
            if (end >= 0) text = text[..end];

            var values = AidaTemp.Matches(text).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.OrdinalIgnoreCase);
            foreach (var id in new[] { "TCPUPKG", "TCPUDIO", "TCPU", "TCC-1-1" })
                if (values.TryGetValue(id, out var s) && double.TryParse(s, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var v) && IsPlausible(v))
                    return v;
        }
        return null;
    }

    // ── 3. Core Temp ────────────────────────────────────────────────────────
    // Documented "CoreTempMappingObject" layout (CORE_TEMP_SHARED_DATA).

    private static double? ReadCoreTemp()
    {
        MemoryMappedFile mmf;
        try { mmf = MemoryMappedFile.OpenExisting("CoreTempMappingObject", MemoryMappedFileRights.Read); }
        catch (FileNotFoundException) { return null; }

        using (mmf)
        using (var view = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        {
            if (view.Capacity < 2686) return null;
            uint cores = view.ReadUInt32(1536);
            uint cpus = view.ReadUInt32(1540);
            uint count = Math.Min(cores * Math.Max(cpus, 1), 256);
            if (count == 0) return null;
            bool fahrenheit = view.ReadByte(2684) != 0;
            bool deltaToTjMax = view.ReadByte(2685) != 0;

            double? max = null;
            for (int i = 0; i < count; i++)
            {
                double t = view.ReadSingle(1544 + i * 4);
                if (deltaToTjMax)
                {
                    int cpu = cores == 0 ? 0 : (int)(i / cores);
                    t = view.ReadUInt32(1024 + Math.Min(cpu, 127) * 4) - t;
                }
                if (fahrenheit) t = (t - 32) * 5 / 9;
                if (IsPlausible(t) && (max is null || t > max)) max = t;
            }
            return max;
        }
    }

    // ── 4. LibreHardwareMonitor / OpenHardwareMonitor desktop apps (WMI) ───

    private static readonly string[] MonitorWmiNames =
    {
        "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CPU Package", "Package", "Core Max", "CPU Core",
    };

    private double? ReadMonitorWmi()
    {
        var now = DateTime.UtcNow;
        if (now < _wmiNextCheck) return _wmiCached?.Value;
        _wmiNextCheck = now.AddSeconds(5);
        _wmiCached = null;
        if (_lhmWmiUnavailable && now < _lhmWmiRetry) return null;

        foreach (var (ns, key) in new[] { (@"root\LibreHardwareMonitor", "lhm_wmi"), (@"root\OpenHardwareMonitor", "ohm_wmi") })
        {
            try
            {
                var scope = new ManagementScope(ns, new ConnectionOptions { Timeout = TimeSpan.FromSeconds(2) });
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT Name, Value, Parent FROM Sensor WHERE SensorType='Temperature'"),
                    new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(3), ReturnImmediately = true, Rewindable = false });
                var found = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (ManagementObject o in searcher.Get())
                {
                    using (o)
                    {
                        string parent = o["Parent"] as string ?? "";
                        if (!parent.Contains("cpu", StringComparison.OrdinalIgnoreCase)) continue;
                        if (o["Name"] is string name && o["Value"] is float f && !found.ContainsKey(name)) found[name] = f;
                    }
                }
                foreach (var n in MonitorWmiNames)
                    if (found.TryGetValue(n, out var v) && IsPlausible(v))
                    {
                        _wmiCached = (v, key);
                        _lastSourceDetail = key;
                        _lhmWmiUnavailable = false;
                        return v;
                    }
            }
            catch (ManagementException) { /* namespace not present: app isn't running */ }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (UnauthorizedAccessException) { }
        }
        // Neither app is running: check again in a minute instead of every 5 seconds
        _lhmWmiUnavailable = true;
        _lhmWmiRetry = now.AddMinutes(1);
        return null;
    }

    private string? _lastSourceDetail;

    /// <summary>For WMI the concrete app ("lhm_wmi" / "ohm_wmi") is reported instead of the generic key.</summary>
    public string Describe(string source) => source == "wmi" ? _lastSourceDetail ?? "lhm_wmi" : source;

    // ── 5. ACPI thermal zone ────────────────────────────────────────────────

    private double? ReadAcpi()
    {
        if (_acpiUnavailable || _acpiStatic) return null;
        var now = DateTime.UtcNow;
        if (now < _acpiNextCheck) return _acpiCached;
        _acpiNextCheck = now.AddSeconds(5);
        _acpiCached = null;

        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature, InstanceName FROM MSAcpi_ThermalZoneTemperature");
            searcher.Options.Timeout = TimeSpan.FromSeconds(3);
            double? best = null;
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    if (o["CurrentTemperature"] is not uint raw) continue;
                    // Fixed placeholder values reported by many desktop boards (27.85 °C / 29.85 °C)
                    if (raw is 3010 or 3030 or 0) continue;
                    double c = raw / 10.0 - 273.15;
                    if (IsPlausible(c) && (best is null || c > best)) best = c;
                }
            }
            if (best is null)
            {
                _acpiUnavailable = true;
                return null;
            }

            // If the value never changes for 10 minutes it is a fixed firmware value, not a sensor: stop using it
            if (_acpiFirst is null || Math.Abs(_acpiFirst.Value - best.Value) > 0.01)
            {
                _acpiFirst = best;
                _acpiFirstTime = now;
            }
            else if (now - _acpiFirstTime > TimeSpan.FromMinutes(10))
            {
                Log.Info("ACPI thermal zone value never changes; it is ignored");
                _acpiStatic = true;
                return null;
            }
            _acpiCached = best;
            return best;
        }
        catch (ManagementException ex)
        {
            Log.Info("ACPI thermal zone not available: " + ex.Message);
            _acpiUnavailable = true;
            return null;
        }
    }

    private static string CString(byte[] bytes)
    {
        int len = Array.IndexOf(bytes, (byte)0);
        return Encoding.Latin1.GetString(bytes, 0, len < 0 ? bytes.Length : len).Trim();
    }
}

/// <summary>
/// Total CPU load from Windows itself (GetSystemTimes). Used only when the sensor library couldn't provide it,
/// e.g. if the hardware monitor failed to open on an unusual system. Costs one system call per reading.
/// </summary>
public sealed class SystemCpuLoad
{
    private ulong _lastIdle, _lastTotal;

    public double? Read()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
            ulong i = idle.ToUlong(), total = kernel.ToUlong() + user.ToUlong(); // kernel time includes idle time
            double? result = null;
            if (_lastTotal != 0 && total > _lastTotal)
            {
                double busy = 1.0 - (double)(i - _lastIdle) / (total - _lastTotal);
                result = Math.Clamp(busy * 100, 0, 100);
            }
            _lastIdle = i;
            _lastTotal = total;
            return result;
        }
        catch { return null; }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low, High;
        public ulong ToUlong() => ((ulong)High << 32) | Low;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
}
