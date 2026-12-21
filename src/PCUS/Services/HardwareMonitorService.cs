using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Pcus.Core;
using Pcus.Models;
using LibreHardwareMonitor.Hardware;

namespace Pcus.Services;

/// <summary>
/// Reads hardware sensors on a background thread.
/// The UI thread never waits for hardware reads: data is delivered through an event when ready.
/// </summary>
public sealed class HardwareMonitorService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private Computer? _computer;
    private Task? _loop;
    private volatile bool _reopenRequested;
    private readonly HashSet<string> _failingHardware = new();
    private IReadOnlyList<string>? _usbDevices;
    private int _collectCount;
    private readonly CpuTemperatureSources _tempSources = new();
    private readonly SystemCpuLoad _systemLoad = new();

    /// <summary>Raised (once) when WMI static info is ready. Called from a background thread.</summary>
    public event Action<StaticSystemInfo>? StaticInfoReady;

    /// <summary>Raised on every refresh. Called from a background thread.</summary>
    public event Action<SensorSnapshot>? SnapshotReady;

    /// <summary>Raised if the sensor driver can't be opened (e.g. no administrator rights, driver blocked).</summary>
    public event Action<string>? SensorError;

    /// <summary>The most recent snapshot (for places like the tray tooltip).</summary>
    public SensorSnapshot? Latest { get; private set; }

    /// <summary>Static info (null if not ready).</summary>
    public StaticSystemInfo? StaticInfo { get; private set; }

    public void Start()
    {
        if (_loop is not null) return;
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    /// <summary>
    /// Closes and reopens the sensors. Called after resuming from sleep/hibernation (some sensors report broken values)
    /// and after the PawnIO driver is installed. Applied in the background on the next cycle.
    /// </summary>
    public void RequestReopen() => _reopenRequested = true;

    private async Task RunAsync(CancellationToken ct)
    {
        // WMI and the sensor driver are independent; start both in parallel (shorter startup)
        var staticTask = Task.Run(SystemInfoService.Read, ct);
        OpenSensors();

        try
        {
            StaticInfo = await staticTask;
            StaticInfoReady?.Invoke(StaticInfo);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Could not read static info", ex);
            SensorError?.Invoke(Loc.F("err_static", ex.Message));
        }

        var interval = AppSettings.Current.RefreshInterval;
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                if (AppSettings.Current.RefreshInterval != interval)
                {
                    interval = AppSettings.Current.RefreshInterval;
                    timer.Period = interval;
                }

                if (_reopenRequested)
                {
                    _reopenRequested = false;
                    Log.Info("Reopening sensors");
                    CloseSensors();
                    OpenSensors();
                }

                try
                {
                    var snapshot = Collect();
                    Latest = snapshot;
                    SnapshotReady?.Invoke(snapshot);
                }
                catch (Exception ex)
                {
                    // A single read error must not stop the loop
                    Log.Error("Sensor read error", ex);
                }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Opens the sensors. Some motherboard/controller drivers can crash on certain systems,
    /// so on failure it retries step by step with the problematic groups turned off.
    /// </summary>
    private void OpenSensors()
    {
        var attempts = new (bool Board, bool Controller, bool Storage)[]
        {
            (true, true, true),
            (true, false, true),   // If USB controllers (HID) are the problem
            (false, false, true),  // If the motherboard sensor chip is the problem
            (false, false, false), // If disk SMART access is the problem
        };

        Exception? last = null;
        foreach (var a in attempts)
        {
            Computer? computer = null;
            try
            {
                computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = false, // RAM is read directly from the Windows API (lighter)
                    IsMotherboardEnabled = a.Board,
                    IsControllerEnabled = a.Controller,
                    IsStorageEnabled = a.Storage,
                    IsNetworkEnabled = false,
                    IsPsuEnabled = false,
                    IsBatteryEnabled = false,
                };
                computer.Open();
                _computer = computer;
                if (!(a.Board && a.Controller && a.Storage))
                    Log.Warn($"Sensors opened in restricted mode: board={a.Board}, controller={a.Controller}, storage={a.Storage}");
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                Log.Error($"Could not open sensors (board={a.Board}, controller={a.Controller}, storage={a.Storage})", ex);
                try { computer?.Close(); } catch { /* ignore */ }
            }
        }

        _computer = null;
        SensorError?.Invoke(Loc.F("err_sensor_open", last?.Message ?? "?"));
    }

    private void CloseSensors()
    {
        try { _computer?.Close(); } catch (Exception ex) { Log.Warn("Error while closing sensors: " + ex.Message); }
        _computer = null;
        _failingHardware.Clear();
        _throttled.Clear();
        _lastFullRead.Clear();
    }

    // ── Collection ──────────────────────────────────────────────────────────

    private SensorSnapshot Collect()
    {
        CpuSensors? cpu = null;
        var gpus = new List<GpuSensors>();
        var storage = new List<StorageSensors>();
        var coolers = new List<CoolerDevice>();
        var board = new BoardSensors(null, Array.Empty<NamedValue>(), Array.Empty<NamedValue>(), Array.Empty<NamedValue>());

        if (_computer is not null)
        {
            foreach (var hw in _computer.Hardware)
            {
                // One device failing to read must not affect the others
                try
                {
                    // Some devices are read less often on purpose (see ShouldThrottle); their last reading is reused
                    string id = hw.Identifier.ToString();
                    if (ShouldThrottle(hw, id) && _throttled.TryGetValue(id, out var cached))
                    {
                        if (cached is GpuSensors cg) gpus.Add(cg);
                        else if (cached is StorageSensors cs) storage.Add(cs);
                        continue;
                    }

                    Update(hw);
                    switch (hw.HardwareType)
                    {
                        case HardwareType.Cpu:
                            cpu ??= ParseCpu(hw);
                            break;
                        case HardwareType.GpuNvidia:
                        case HardwareType.GpuAmd:
                        case HardwareType.GpuIntel:
                            var g = ParseGpu(hw);
                            gpus.Add(g);
                            Remember(id, g);
                            break;
                        case HardwareType.Storage:
                            var st = ParseStorage(hw);
                            storage.Add(st);
                            Remember(id, st);
                            break;
                        case HardwareType.Motherboard:
                            board = ParseBoard(hw);
                            break;
                        case HardwareType.Cooler:
                            coolers.Add(ParseCooler(hw));
                            break;
                    }
                }
                catch (Exception ex)
                {
                    // Don't log the same error every second
                    if (_failingHardware.Add(hw.Name))
                        Log.Error($"Could not read hardware: {hw.Name} ({hw.HardwareType})", ex);
                }
            }
        }

        cpu = CompleteCpu(cpu, board);

        // Discrete graphics cards first
        gpus.Sort((a, b) => a.IsIntegrated.CompareTo(b.IsIntegrated));

        // Connected USB devices rarely change: once every 10 readings (the WMI query is relatively expensive)
        if (_collectCount++ % 10 == 0)
        {
            try { _usbDevices = SystemInfoService.ReadUsbDevices(); }
            catch (Exception ex) { Log.Warn("Could not read USB devices: " + ex.Message); }
        }

        return new SensorSnapshot(DateTime.Now, cpu, gpus, ReadMemory(), storage, board, coolers, _computer is not null, _usbDevices);
    }

    /// <summary>
    /// Fills in what the processor sensor couldn't provide, from other real sources:
    /// temperature from the motherboard chip or a backup source (HWiNFO / AIDA64 / Core Temp / LHM WMI / ACPI),
    /// total load from Windows (GetSystemTimes) if the sensor driver couldn't be opened at all.
    /// </summary>
    private CpuSensors? CompleteCpu(CpuSensors? cpu, BoardSensors board)
    {
        double? load = cpu?.Load ?? _systemLoad.Read();
        if (cpu is not null && cpu.Temperature is not null) return cpu.Load is null ? cpu with { Load = load } : cpu;

        double? temp = null;
        string? source = null;

        // Motherboard Super I/O "CPU" input (thermal diode/socket sensor measured by the board)
        var boardCpu = board.Temperatures.FirstOrDefault(t => t.Name.Equals("CPU", StringComparison.OrdinalIgnoreCase) ||
                                                              t.Name.Equals("CPU Core", StringComparison.OrdinalIgnoreCase) ||
                                                              t.Name.Equals("CPU Socket", StringComparison.OrdinalIgnoreCase) ||
                                                              t.Name.StartsWith("CPU (", StringComparison.OrdinalIgnoreCase) ||
                                                              t.Name.Equals("CPUTIN", StringComparison.OrdinalIgnoreCase));
        if (boardCpu is not null && IsPlausibleTemp(boardCpu.Value)) { temp = boardCpu.Value; source = "board"; }
        else if (_tempSources.TryRead(out var v, out var key)) { temp = v; source = _tempSources.Describe(key); }

        if (cpu is null)
        {
            if (temp is null && load is null) return null;
            return new CpuSensors("CPU", load, temp, null, null, null, null,
                Array.Empty<NamedValue>(), Array.Empty<NamedValue>(), Array.Empty<CpuCore>(), source);
        }
        return cpu with { Temperature = temp, TemperatureSource = source, Load = load };
    }

    // ── Polling that would otherwise cost power or wear ─────────────────────

    private readonly Dictionary<string, object> _throttled = new();
    private readonly Dictionary<string, DateTime> _lastFullRead = new();
    private HashSet<string>? _hddModels;
    private DateTime _powerChecked = DateTime.MinValue;
    private bool _onBattery;

    private void Remember(string id, object reading)
    {
        _throttled[id] = reading;
        _lastFullRead[id] = DateTime.UtcNow;
    }

    /// <summary>
    /// • Hard disks (HDD): SMART queries every second keep the platters from spinning down and can cause
    ///   head-parking clicks on some models (reported for HWiNFO/AIDA64 too). HDDs are read once a minute.
    /// • Laptops on battery: querying a sleeping discrete NVIDIA/AMD GPU wakes it up (Optimus/Hybrid graphics) and
    ///   drains the battery. On battery the discrete GPU is read every 15 seconds instead of every refresh.
    /// </summary>
    private bool ShouldThrottle(IHardware hw, string id)
    {
        if (!_lastFullRead.TryGetValue(id, out var last)) return false;
        var age = DateTime.UtcNow - last;

        if (hw.HardwareType == HardwareType.Storage)
        {
            _hddModels ??= StaticInfo?.Disks.Where(d => d.Media == DiskMedia.Hdd && d.Model is not null)
                                            .Select(d => d.Model!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _hddModels is not null && _hddModels.Contains(hw.Name.Trim()) && age < TimeSpan.FromMinutes(1);
        }

        if (hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd)
        {
            if (DateTime.UtcNow - _powerChecked > TimeSpan.FromSeconds(10))
            {
                _powerChecked = DateTime.UtcNow;
                _onBattery = PowerInfo.OnBattery();
            }
            bool discrete = _throttled.TryGetValue(id, out var r) && r is GpuSensors { IsIntegrated: false };
            return _onBattery && discrete && age < TimeSpan.FromSeconds(15);
        }
        return false;
    }

    private static void Update(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) Update(sub);
    }

    private static List<ISensor> AllSensors(IHardware hw)
    {
        var list = new List<ISensor>(hw.Sensors);
        foreach (var sub in hw.SubHardware) list.AddRange(AllSensors(sub));
        return list;
    }

    private static double? Val(ISensor? s)
    {
        if (s?.Value is not float f || float.IsNaN(f) || float.IsInfinity(f)) return null;
        return f;
    }

    /// <summary>The first sensor found among the given names that has a valid value.</summary>
    private static double? First(List<ISensor> sensors, SensorType type, params string[] names)
    {
        foreach (var name in names)
        {
            var s = sensors.FirstOrDefault(x => x.SensorType == type && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (Val(s) is double v) return v;
        }
        return null;
    }

    /// <summary>The first temperature sensor among the given names with a plausible value (above 0 and below 125 °C).</summary>
    private static double? FirstTemp(List<ISensor> sensors, params string[] names)
    {
        foreach (var name in names)
        {
            var v = Val(sensors.FirstOrDefault(x => x.SensorType == SensorType.Temperature && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
            if (IsPlausibleTemp(v)) return v;
        }
        return null;
    }

    private static bool IsPlausibleTemp(double? v) => v is > 1 and < 125;

    private static double? FirstContaining(List<ISensor> sensors, SensorType type, string part)
        => sensors.Where(x => x.SensorType == type && x.Name.Contains(part, StringComparison.OrdinalIgnoreCase))
                  .Select(Val).FirstOrDefault(v => v is not null);

    // ── Processor ───────────────────────────────────────────────────────────

    private static CpuSensors ParseCpu(IHardware hw)
    {
        var s = AllSensors(hw);

        // A temperature of 0 means the sensor couldn't be read (e.g. AMD SMN access without the PawnIO driver),
        // so only plausible values count. AMD Ryzen: "Core (Tctl/Tdie)", then CCD sensors; Intel: "CPU Package".
        var temp = FirstTemp(s, "Core (Tctl/Tdie)", "Core (Tdie)", "Core (Tctl)", "CPU Package", "Package",
                             "CCDs Max (Tdie)", "CCD1 (Tdie)", "Core Max", "Core Average", "CCDs Average (Tdie)")
                   ?? s.Where(x => x.SensorType == SensorType.Temperature && !x.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                       .Select(Val).FirstOrDefault(IsPlausibleTemp);

        var voltage = First(s, SensorType.Voltage, "Core (SVI2 TFN)", "Core (SVI3 TFN)", "CPU Core", "Core (VID)")
                      ?? FirstContaining(s, SensorType.Voltage, "Core");

        // Core names: "Core #3" / "CPU Core #3" on most CPUs. Intel hybrid CPUs (12th gen and later) use
        // "P-Core #3" / "E-Core #2" (and "CPU P-Core #3"). P-cores are numbered first, then E-cores.
        int pCount = s.Select(x => CoreIndex.Match(x.Name)).Where(m => m.Success && m.Groups[1].Value.Equals("P", StringComparison.OrdinalIgnoreCase))
                      .Select(m => int.Parse(m.Groups[2].Value)).DefaultIfEmpty(0).Max();

        var cores = new SortedDictionary<int, (List<double> Loads, double? Clock, double? Temp)>();
        var coreLoads = new List<NamedValue>();
        var coreTemps = new List<NamedValue>();
        var clocks = new List<double>();
        foreach (var x in s)
        {
            if (Val(x) is not double v) continue;
            var m = CoreIndex.Match(x.Name);
            if (!m.Success) continue;
            bool cpuPrefix = m.Groups[0].Value.StartsWith("CPU", StringComparison.OrdinalIgnoreCase);
            string kind = m.Groups[1].Value.ToUpperInvariant();
            int idx = int.Parse(m.Groups[2].Value) + (kind == "E" ? pCount : 0);
            string rest = x.Name.Substring(m.Length).Trim();
            if (!cores.TryGetValue(idx, out var c)) c = (new List<double>(), null, null);

            // Load: "CPU Core #3" or "CPU Core #3 Thread #1"
            if (x.SensorType == SensorType.Load && cpuPrefix && (rest.Length == 0 || rest.StartsWith("Thread", StringComparison.OrdinalIgnoreCase)))
            { c.Loads.Add(v); coreLoads.Add(new NamedValue(x.Name, v)); }
            // Clock / temperature: exact core name only, so "Core #1 (Effective)" or Intel's
            // "Core #1 Distance to TjMax" sensors don't get mixed in
            else if (x.SensorType == SensorType.Clock && !cpuPrefix && rest.Length == 0 && v > 0)
            { c.Clock = v; clocks.Add(v); }
            else if (x.SensorType == SensorType.Temperature && !cpuPrefix && rest.Length == 0 && v is > 0 and < 125)
            { c.Temp = v; coreTemps.Add(new NamedValue(x.Name, v)); }
            else continue;
            cores[idx] = c;
        }
        coreTemps.AddRange(s.Where(x => x.SensorType == SensorType.Temperature && x.Name.StartsWith("CCD", StringComparison.OrdinalIgnoreCase))
                            .Where(x => Val(x) is > 0).Select(x => new NamedValue(x.Name, Val(x)!.Value)));
        var coreList = cores.Select(kv => new CpuCore(kv.Key, kv.Value.Loads.Count > 0 ? kv.Value.Loads.Average() : null, kv.Value.Clock, kv.Value.Temp)).ToList();

        return new CpuSensors(
            Name: hw.Name,
            Load: First(s, SensorType.Load, "CPU Total"),
            Temperature: temp,
            ClockMhz: clocks.Count > 0 ? clocks.Average() : null,
            MaxCoreClockMhz: clocks.Count > 0 ? clocks.Max() : null,
            PowerW: First(s, SensorType.Power, "Package", "CPU Package"),
            CoreVoltage: voltage,
            CoreLoads: coreLoads,
            CoreTemps: coreTemps,
            Cores: coreList,
            TemperatureSource: temp is null ? null : "cpu");
    }

    private static readonly Regex CoreIndex = new(@"^(?:CPU )?(?:([PE])-)?Core #(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // ── Graphics card ───────────────────────────────────────────────────────

    private static readonly Regex DiscreteHint = new(@"\bRX\b|Pro\s*W|Arc.*\b[AB]\d{3}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static GpuSensors ParseGpu(IHardware hw)
    {
        var s = AllSensors(hw);
        var vendor = hw.HardwareType switch
        {
            HardwareType.GpuNvidia => "NVIDIA",
            HardwareType.GpuAmd => "AMD",
            _ => "Intel",
        };
        bool integrated = hw.HardwareType != HardwareType.GpuNvidia
                          && hw.Name.Contains("Graphics", StringComparison.OrdinalIgnoreCase)
                          && !DiscreteHint.IsMatch(hw.Name);

        var fans = s.Where(x => x.SensorType == SensorType.Fan).Select(Val).Where(v => v is not null).Select(v => v!.Value).ToList();
        var fanControls = s.Where(x => x.SensorType == SensorType.Control && x.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase))
                           .Select(Val).Where(v => v is not null).Select(v => v!.Value).ToList();

        return new GpuSensors(
            Name: hw.Name,
            Vendor: vendor,
            IsIntegrated: integrated,
            // A sleeping laptop GPU (or an idle card with zero-RPM firmware quirks) can report 0 °C: treated as no data
            Temperature: FirstTemp(s, "GPU Core", "GPU Temperature", "GPU Edge", "GPU GFX"),
            HotSpot: FirstTemp(s, "GPU Hot Spot", "GPU Hotspot"),
            Load: First(s, SensorType.Load, "GPU Core", "D3D 3D", "GPU"),
            CoreClockMhz: First(s, SensorType.Clock, "GPU Core"),
            MemoryClockMhz: First(s, SensorType.Clock, "GPU Memory"),
            PowerW: First(s, SensorType.Power, "GPU Package", "GPU Power", "GPU Board Power", "GPU Core"),
            VramUsedMb: First(s, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
            VramTotalMb: First(s, SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total"),
            FanRpms: fans,
            FanPercent: fanControls.Count > 0 ? fanControls.Average() : null,
            CoreVoltage: First(s, SensorType.Voltage, "GPU Core", "GPU Voltage", "GPU"),
            Fans: s.Where(x => x.SensorType == SensorType.Fan && Val(x) is not null).Select(x => new NamedValue(x.Name, Val(x)!.Value)).ToList());
    }

    // ── Storage ─────────────────────────────────────────────────────────────

    private static StorageSensors ParseStorage(IHardware hw)
    {
        var s = AllSensors(hw);

        double? health = First(s, SensorType.Level, "Remaining Life", "Life", "Remaining life", "SSD Life Left");
        if (health is null && First(s, SensorType.Level, "Percentage Used") is double used)
            health = 100 - used; // NVMe: "Percentage Used" is the consumed part of the drive's life
        if (health is not null) health = Math.Clamp(health.Value, 0, 100);

        var temp = s.Where(x => x.SensorType == SensorType.Temperature).Select(Val).FirstOrDefault(v => v is > 0 and < 100);

        return new StorageSensors(
            Name: hw.Name,
            Identifier: hw.Identifier.ToString(),
            Temperature: temp,
            HealthPercent: health,
            ReadBytesPerSec: First(s, SensorType.Throughput, "Read Rate"),
            WriteBytesPerSec: First(s, SensorType.Throughput, "Write Rate"),
            All: s.Where(x => Val(x) is not null).Select(x => new SensorReading(x.Name, x.SensorType.ToString(), Val(x)!.Value)).ToList());
    }

    // ── Motherboard ─────────────────────────────────────────────────────────

    private static readonly Regex PumpName = new(@"Pump|AIO|W_PUMP|Water", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static BoardSensors ParseBoard(IHardware hw)
    {
        var s = AllSensors(hw);

        // Filter out invalid readings (unconnected thermistors usually show -55, 0 or 127)
        var temps = s.Where(x => x.SensorType == SensorType.Temperature)
                     .Select(x => (x.Name, V: Val(x)))
                     .Where(t => t.V is > 5 and < 115)
                     .Select(t => new NamedValue(t.Name, t.V!.Value))
                     .ToList();

        // Fan headers that don't spin are hidden (no fan connected or sensor unsupported)
        var fanSensors = s.Where(x => x.SensorType == SensorType.Fan)
                          .Select(x => (x.Name, V: Val(x)))
                          .Where(t => t.V is > 0 and < 20000)
                          .Select(t => new NamedValue(t.Name, t.V!.Value))
                          .ToList();

        var pumps = fanSensors.Where(f => PumpName.IsMatch(f.Name)).ToList();
        var fans = fanSensors.Where(f => !PumpName.IsMatch(f.Name)).ToList();

        // Voltages (unconnected inputs report 0 or meaningless values)
        var volts = s.Where(x => x.SensorType == SensorType.Voltage)
                     .Select(x => (x.Name, V: Val(x)))
                     .Where(t => t.V is > 0.2 and < 20)
                     .Select(t => new NamedValue(t.Name, t.V!.Value))
                     .ToList();

        // Fan control percentages (only those matching spinning fans are meaningful)
        var controls = s.Where(x => x.SensorType == SensorType.Control)
                        .Select(x => (x.Name, V: Val(x)))
                        .Where(t => t.V is >= 0 and <= 100)
                        .Select(t => new NamedValue(t.Name, t.V!.Value))
                        .ToList();

        return new BoardSensors(hw.SubHardware.FirstOrDefault()?.Name, temps, fans, pumps, volts, controls);
    }

    private static CoolerDevice ParseCooler(IHardware hw)
    {
        var s = AllSensors(hw);
        var all = s.Where(x => x.SensorType == SensorType.Fan && Val(x) is not null)
                   .Select(x => new NamedValue(x.Name, Val(x)!.Value)).ToList();
        var liquid = s.Where(x => x.SensorType == SensorType.Temperature).Select(Val).FirstOrDefault(v => v is > 0 and < 100);
        return new CoolerDevice(
            hw.Name,
            all.Where(f => !PumpName.IsMatch(f.Name)).ToList(),
            all.Where(f => PumpName.IsMatch(f.Name)).ToList(),
            liquid);
    }

    // ── Memory (Windows API) ────────────────────────────────────────────────

    private static class PowerInfo
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SystemPowerStatus
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

        /// <summary>True only on a battery-powered device that is currently unplugged.</summary>
        public static bool OnBattery()
            => GetSystemPowerStatus(out var s) && s.ACLineStatus == 0 && s.BatteryFlag != 128 && s.BatteryFlag != 255;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    private static MemorySensors ReadMemory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status)) return new MemorySensors(null, null, null);
        double total = status.TotalPhys, avail = status.AvailPhys;
        return new MemorySensors(total, avail, total > 0 ? (total - avail) / total * 100 : null,
            status.TotalPageFile, status.AvailPageFile);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(3)); } catch { /* ignore on shutdown */ }
        CloseSensors();
        _cts.Dispose();
    }
}
