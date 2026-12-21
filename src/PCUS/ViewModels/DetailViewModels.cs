using System.Collections.ObjectModel;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>A row of the spec table.</summary>
public sealed class SpecItem : ObservableObject
{
    private string _value = Fmt.None;
    private string? _tooltip;

    public SpecItem(string labelKey) => LabelKey = labelKey;

    public string LabelKey { get; }
    public string Label => Loc.T(LabelKey);
    public string Value { get => _value; set => Set(ref _value, value); }
    public string? Tooltip { get => _tooltip; set => Set(ref _tooltip, value); }
    /// <summary>Shown dimmed if the value couldn't be read.</summary>
    public bool IsMissing => _value == Fmt.NoData || _value == Fmt.None;

    public void Update(string? value, string? tooltip = null)
    {
        Value = string.IsNullOrWhiteSpace(value) ? Fmt.NoData : value;
        Tooltip = tooltip;
        OnPropertyChanged(nameof(IsMissing));
    }

    public void RefreshLabel() => OnPropertyChanged(nameof(Label));
}

/// <summary>A single core tile on the detail page.</summary>
public sealed class CoreTileViewModel : ObservableObject
{
    private double _load;
    private string _loadText = Fmt.None;
    private string _clockText = Fmt.None;
    private string _tempText = "";
    private Level _tempLevel = Level.Unknown;

    public CoreTileViewModel(int index) => Index = index;

    public int Index { get; }
    public string Title => Loc.F("core_n", Index);
    public double Load { get => _load; set => Set(ref _load, value); }
    public string LoadText { get => _loadText; set => Set(ref _loadText, value); }
    public string ClockText { get => _clockText; set => Set(ref _clockText, value); }
    public string TempText { get => _tempText; set => Set(ref _tempText, value); }
    public Level TempLevel { get => _tempLevel; set => Set(ref _tempLevel, value); }
    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

/// <summary>Common base of detail pages: receives live data in the background, applies it on the UI thread.</summary>
public abstract class DetailViewModelBase : ObservableObject
{
    protected readonly SynchronizationContext Ui;
    protected StaticSystemInfo? Static;

    protected DetailViewModelBase(HardwareMonitorService service, SynchronizationContext ui)
    {
        Ui = ui;
        service.StaticInfoReady += info => { Static = info; Ui.Post(_ => Safe(() => OnStatic(info)), null); };
        service.SnapshotReady += s => Ui.Post(_ => Safe(() => OnSnapshot(s)), null);
        Loc.Changed += () => Safe(OnLanguageChanged);
    }

    protected abstract void OnStatic(StaticSystemInfo info);
    protected abstract void OnSnapshot(SensorSnapshot s);
    protected virtual void OnLanguageChanged()
    {
        if (Static is not null) OnStatic(Static);
    }

    /// <summary>Length: the last 5 minutes based on the refresh rate in settings.</summary>
    protected static int HistoryCapacity => AppSettings.Current.HistoryPoints;

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.Error(GetType().Name + " update failed", ex); }
    }
}

// ═════════════════════════════════════════════════════════════════════════════
//  PROCESSOR
// ═════════════════════════════════════════════════════════════════════════════

public sealed class CpuDetailViewModel : DetailViewModelBase
{
    private readonly History _load = new(HistoryCapacity);
    private readonly History _temp = new(HistoryCapacity);

    private string _name = Loc.T("cpu_detecting");
    private string _subtitle = "";
    private double _loadValue;
    private string _loadText = Fmt.None;
    private string _tempText = Fmt.None;
    private Level _tempLevel = Level.Unknown;
    private string _maxTempText = Fmt.None;
    private string _clockText = Fmt.None;
    private string _maxClockText = Fmt.None;
    private string _powerText = Fmt.None;
    private string _voltageText = Fmt.None;
    private string _tempSourceText = "";
    private double[] _loadHistory = Array.Empty<double>();
    private double[] _tempHistory = Array.Empty<double>();
    private double? _maxTemp;
    private double? _maxClock;
    private string? _benchmarkName;
    private bool _hasCores;

    public CpuDetailViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui)
    {
        OpenPassMarkCommand = new RelayCommand(_ => OpenPassMark(), _ => _benchmarkName is not null);
        foreach (var key in new[] { "sp_vendor", "sp_model", "sp_socket", "sp_arch", "sp_process", "sp_cores", "sp_threads",
                                    "sp_base_clock", "sp_max_seen", "sp_l1", "sp_l2", "sp_l3" })
            Specs.Add(new SpecItem(key));
    }

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public double LoadValue { get => _loadValue; private set => Set(ref _loadValue, value); }
    public string LoadText { get => _loadText; private set => Set(ref _loadText, value); }
    public string TempText { get => _tempText; private set => Set(ref _tempText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }
    public string MaxTempText { get => _maxTempText; private set => Set(ref _maxTempText, value); }
    public string ClockText { get => _clockText; private set => Set(ref _clockText, value); }
    public string MaxClockText { get => _maxClockText; private set => Set(ref _maxClockText, value); }
    public string PowerText { get => _powerText; private set => Set(ref _powerText, value); }
    public string VoltageText { get => _voltageText; private set => Set(ref _voltageText, value); }
    /// <summary>Where the temperature comes from (shown under the value, e.g. "Source: motherboard sensor").</summary>
    public string TempSourceText { get => _tempSourceText; private set => Set(ref _tempSourceText, value); }
    public double[] LoadHistory { get => _loadHistory; private set => Set(ref _loadHistory, value); }
    public double[] TempHistory { get => _tempHistory; private set => Set(ref _tempHistory, value); }
    public int Capacity => HistoryCapacity;
    public bool HasCores { get => _hasCores; private set => Set(ref _hasCores, value); }

    public ObservableCollection<SpecItem> Specs { get; } = new();
    public ObservableCollection<CoreTileViewModel> Cores { get; } = new();
    public RelayCommand OpenPassMarkCommand { get; }

    protected override void OnStatic(StaticSystemInfo info)
    {
        var c = info.Cpu;
        if (c.Name is not null) Name = c.Name;
        var arch = HardwareDatabase.LookupCpu(c.Name);
        string? archNote = arch is null ? null : Loc.T("src_family");

        var parts = new List<string>();
        if (c.Manufacturer is not null) parts.Add(Vendor(c.Manufacturer));
        if (c.Socket is not null) parts.Add(c.Socket);
        if (arch is not null) parts.Add(arch.Architecture);
        Subtitle = string.Join("  ·  ", parts);

        Spec("sp_vendor", c.Manufacturer is null ? null : Vendor(c.Manufacturer));
        Spec("sp_model", c.Name);
        Spec("sp_socket", c.Socket);
        Spec("sp_arch", arch?.Architecture, archNote);
        Spec("sp_process", arch?.Process, archNote);
        Spec("sp_cores", c.Cores?.ToString());
        Spec("sp_threads", c.Threads?.ToString());
        Spec("sp_base_clock", c.BaseClockMhz is double b ? Fmt.Ghz(b) : null);
        Spec("sp_l1", c.L1CacheKb is int l1 ? Cache(l1) : null, Loc.T("cache_total_tip"));
        Spec("sp_l2", c.L2CacheKb is int l2 ? Cache(l2) : null, Loc.T("cache_total_tip"));
        Spec("sp_l3", c.L3CacheKb is int l3 ? Cache(l3) : null);
        UpdateMaxClockSpec();
        foreach (var s in Specs) s.RefreshLabel();
        foreach (var t in Cores) t.RefreshTitle();
    }

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var s = snap.Cpu;
        _load.Add(s?.Load);
        _temp.Add(s?.Temperature);
        LoadHistory = _load.ToArray();
        TempHistory = _temp.ToArray();
        if (s is null) return;

        _benchmarkName ??= s.Name;
        OpenPassMarkCommand.RaiseCanExecuteChanged();
        if (Static?.Cpu.Name is null && Name == Loc.T("cpu_detecting")) Name = s.Name;

        var st = AppSettings.Current;
        LoadValue = s.Load ?? 0;
        LoadText = Fmt.Number(s.Load);
        TempText = s.Temperature is null ? Fmt.NoData : Fmt.Temp(s.Temperature);
        TempLevel = Levels.FromTemp(s.Temperature, st.CpuTempWarn, st.CpuTempHot);
        TempSourceText = s.TemperatureSource is null ? Loc.T("tsrc_none") : Loc.F("tsrc_fmt", Loc.T("tsrc_" + s.TemperatureSource));
        if (s.Temperature is double t && (_maxTemp is null || t > _maxTemp)) _maxTemp = t;
        MaxTempText = _maxTemp is null ? Fmt.None : Fmt.Temp(_maxTemp);
        ClockText = s.ClockMhz is null ? Fmt.NoData : Fmt.Ghz(s.ClockMhz);
        if (s.MaxCoreClockMhz is double mc && (_maxClock is null || mc > _maxClock)) { _maxClock = mc; UpdateMaxClockSpec(); }
        MaxClockText = _maxClock is null ? Fmt.None : Fmt.Ghz(_maxClock);
        PowerText = s.PowerW is null ? Fmt.Unsupported : Fmt.Watt(s.PowerW);
        VoltageText = s.CoreVoltage is null ? Fmt.Unsupported : Fmt.Volt(s.CoreVoltage);

        // Cores: only those reported by the sensor (no fake tiles)
        foreach (var core in s.Cores)
        {
            var tile = Cores.FirstOrDefault(c => c.Index == core.Index);
            if (tile is null)
            {
                tile = new CoreTileViewModel(core.Index);
                int pos = 0;
                while (pos < Cores.Count && Cores[pos].Index < core.Index) pos++;
                Cores.Insert(pos, tile);
            }
            tile.Load = core.Load ?? 0;
            tile.LoadText = Fmt.Percent(core.Load);
            tile.ClockText = core.ClockMhz is null ? Fmt.None : Fmt.Ghz(core.ClockMhz);
            tile.TempText = core.Temperature is null ? "" : Fmt.Temp(core.Temperature);
            tile.TempLevel = Levels.FromTemp(core.Temperature, st.CpuTempWarn, st.CpuTempHot);
        }
        HasCores = Cores.Count > 0;
    }

    private void UpdateMaxClockSpec()
        => Spec("sp_max_seen", _maxClock is null ? null : Fmt.Ghz(_maxClock), Loc.T("max_seen_tip"));

    private void Spec(string key, string? value, string? tooltip = null)
        => Specs.FirstOrDefault(s => s.LabelKey == key)?.Update(value, tooltip);

    private static string Cache(int kb) => kb >= 1024 ? string.Format(Loc.Culture, "{0:0.#} MB", kb / 1024.0) : $"{kb} KB";

    private static string Vendor(string m)
        => m.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "AMD"
         : m.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel"
         : m;

    /// <summary>Opens PassMark's CPU page (results are not made up in the app; they're shown at the source).</summary>
    private void OpenPassMark()
    {
        if (_benchmarkName is null) return;
        Shell.OpenUrl("https://www.cpubenchmark.net/cpu.php?cpu=" + Uri.EscapeDataString(_benchmarkName).Replace("%20", "+"));
    }
}

// ═════════════════════════════════════════════════════════════════════════════
//  GRAPHICS CARD
// ═════════════════════════════════════════════════════════════════════════════

public sealed class FanTileViewModel : ObservableObject
{
    private string _rpmText = Fmt.None;

    public FanTileViewModel(string key) => Key = key;
    public string Key { get; }
    public string Title => Key.Replace("GPU ", "");
    public string RpmText { get => _rpmText; set => Set(ref _rpmText, value); }
}

public sealed class GpuDetailViewModel : DetailViewModelBase
{
    private readonly History _load = new(HistoryCapacity);
    private readonly History _vram = new(HistoryCapacity);
    private readonly History _temp = new(HistoryCapacity);

    private string _name = Loc.T("gpu_detecting");
    private string _subtitle = "";
    private bool _isPresent = true;
    private double _loadValue;
    private string _loadText = Fmt.None;
    private string _tempText = Fmt.None;
    private Level _tempLevel = Level.Unknown;
    private string _hotSpotText = "";
    private string _maxTempText = Fmt.None;
    private string _vramText = Fmt.None;
    private double _vramPercent;
    private string _vramPercentText = Fmt.None;
    private string _powerText = Fmt.None;
    private string _voltageText = Fmt.None;
    private string _fanPercentText = Fmt.None;
    private double[] _loadHistory = Array.Empty<double>();
    private double[] _vramHistory = Array.Empty<double>();
    private double[] _tempHistory = Array.Empty<double>();
    private double? _maxTemp;
    private double? _vramTotalMb;
    private string? _sensorName;
    private bool _hasFans;

    public GpuDetailViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui)
    {
        foreach (var key in new[] { "sp_gpu_vendor", "sp_board_partner", "sp_arch", "sp_process", "sp_vram_size", "sp_vram_type",
                                    "sp_bus", "sp_bandwidth", "sp_core_clock", "sp_mem_clock", "sp_driver", "sp_directx", "sp_vulkan" })
            Specs.Add(new SpecItem(key));
    }

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public bool IsPresent { get => _isPresent; private set => Set(ref _isPresent, value); }
    public double LoadValue { get => _loadValue; private set => Set(ref _loadValue, value); }
    public string LoadText { get => _loadText; private set => Set(ref _loadText, value); }
    public string TempText { get => _tempText; private set => Set(ref _tempText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }
    public string HotSpotText { get => _hotSpotText; private set => Set(ref _hotSpotText, value); }
    public string MaxTempText { get => _maxTempText; private set => Set(ref _maxTempText, value); }
    public string VramText { get => _vramText; private set => Set(ref _vramText, value); }
    public double VramPercent { get => _vramPercent; private set => Set(ref _vramPercent, value); }
    public string VramPercentText { get => _vramPercentText; private set => Set(ref _vramPercentText, value); }
    public string PowerText { get => _powerText; private set => Set(ref _powerText, value); }
    public string VoltageText { get => _voltageText; private set => Set(ref _voltageText, value); }
    public string FanPercentText { get => _fanPercentText; private set => Set(ref _fanPercentText, value); }
    public double[] LoadHistory { get => _loadHistory; private set => Set(ref _loadHistory, value); }
    public double[] VramHistory { get => _vramHistory; private set => Set(ref _vramHistory, value); }
    public double[] TempHistory { get => _tempHistory; private set => Set(ref _tempHistory, value); }
    public int Capacity => HistoryCapacity;
    public bool HasFans { get => _hasFans; private set => Set(ref _hasFans, value); }

    public ObservableCollection<SpecItem> Specs { get; } = new();
    public ObservableCollection<FanTileViewModel> Fans { get; } = new();

    protected override void OnStatic(StaticSystemInfo info) => RefreshSpecs();

    protected override void OnLanguageChanged()
    {
        RefreshSpecs();
        foreach (var s in Specs) s.RefreshLabel();
    }

    private GpuInfo? MatchInfo()
    {
        var infos = Static?.Gpus ?? Array.Empty<GpuInfo>();
        if (_sensorName is null) return infos.FirstOrDefault();
        var key = GpuCardViewModel.Normalize(_sensorName);
        return infos.FirstOrDefault(i => i.Name is not null && (GpuCardViewModel.Normalize(i.Name).Contains(key) || key.Contains(GpuCardViewModel.Normalize(i.Name))))
               ?? (infos.Count == 1 ? infos[0] : null);
    }

    private void RefreshSpecs()
    {
        var info = MatchInfo();
        var name = _sensorName ?? info?.Name;
        if (name is not null) Name = name;

        var arch = HardwareDatabase.LookupGpuArch(name);
        var mem = HardwareDatabase.LookupGpuMemory(name, _vramTotalMb);
        var vendor = name is null ? null
            : name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
            : name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD"
            : name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : null;
        var partner = info?.BoardPartner is { } p && p != vendor ? p
                    : info?.IsReferenceDesign == true ? Loc.T("reference_design") : null;

        var parts = new List<string>();
        if (partner is not null) parts.Add(partner);
        if (arch is not null) parts.Add(arch.Architecture);
        Subtitle = string.Join("  ·  ", parts);

        Spec("sp_gpu_vendor", vendor);
        Spec("sp_board_partner", partner, Loc.T("partner_tip"));
        Spec("sp_arch", arch?.Architecture, arch is null ? null : Loc.T("src_family"));
        Spec("sp_process", arch?.Process, arch is null ? null : Loc.T("src_family"));
        Spec("sp_vram_size", _vramTotalMb is double t ? Fmt.MegaBytes(t) : null);
        Spec("sp_vram_type", mem?.Type, mem is null ? null : Loc.T("ref_spec_tip"));
        Spec("sp_bus", mem is null ? null : $"{mem.BusBits}-bit", mem is null ? null : Loc.T("ref_spec_tip"));
        Spec("sp_bandwidth", mem is null ? null : string.Format(Loc.Culture, "{0:0.#} GB/s", mem.BandwidthGBs), mem is null ? null : Loc.T("ref_spec_tip"));
        Spec("sp_driver", info?.DriverVersion);
        Spec("sp_directx", arch?.DirectX, arch is null ? null : Loc.T("src_family"));
        var vk = HardwareDatabase.VulkanVersion();
        Spec("sp_vulkan", vk is null ? null : Loc.F("vulkan_fmt", vk), Loc.T("vulkan_tip"));
    }

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var g = snap.Gpus.FirstOrDefault();
        double? vramPct = g?.VramUsedMb is double u && g.VramTotalMb is double tot && tot > 0 ? u / tot * 100 : null;
        _load.Add(g?.Load);
        _vram.Add(vramPct);
        _temp.Add(g?.Temperature);
        LoadHistory = _load.ToArray();
        VramHistory = _vram.ToArray();
        TempHistory = _temp.ToArray();

        if (g is null)
        {
            IsPresent = (Static?.Gpus.Count ?? 0) > 0 || !snap.DriverLoaded;
            return;
        }
        IsPresent = true;

        bool specsDirty = _sensorName != g.Name || _vramTotalMb != g.VramTotalMb;
        _sensorName = g.Name;
        _vramTotalMb = g.VramTotalMb;
        if (specsDirty) RefreshSpecs();

        var st = AppSettings.Current;
        LoadValue = g.Load ?? 0;
        LoadText = Fmt.Number(g.Load);
        TempText = g.Temperature is null ? Fmt.NoData : Fmt.Temp(g.Temperature);
        TempLevel = Levels.FromTemp(g.Temperature, st.GpuTempWarn, st.GpuTempHot);
        HotSpotText = g.HotSpot is null ? "" : Loc.F("hotspot_fmt", Fmt.Temp(g.HotSpot));
        if (g.Temperature is double t && (_maxTemp is null || t > _maxTemp)) _maxTemp = t;
        MaxTempText = _maxTemp is null ? Fmt.None : Fmt.Temp(_maxTemp);

        if (g.VramUsedMb is double used && g.VramTotalMb is double total && total > 0)
        {
            VramText = $"{Fmt.MegaBytes(used)} / {Fmt.MegaBytes(total)}";
            VramPercent = used / total * 100;
            VramPercentText = Fmt.Number(VramPercent);
        }
        else
        {
            VramText = Fmt.NoData;
            VramPercent = 0;
            VramPercentText = Fmt.None;
        }

        PowerText = g.PowerW is null ? Fmt.Unsupported : Fmt.Watt(g.PowerW);
        VoltageText = g.CoreVoltage is null ? Fmt.Unsupported : Fmt.Volt(g.CoreVoltage);
        Spec("sp_core_clock", g.CoreClockMhz is null ? null : Fmt.Mhz(g.CoreClockMhz));
        Spec("sp_mem_clock", g.MemoryClockMhz is null ? null : Fmt.Mhz(g.MemoryClockMhz), Loc.T("mem_clock_tip"));
        FanPercentText = g.FanPercent is null ? Fmt.Unsupported : Fmt.Percent(g.FanPercent);

        // Fans: only those reported by the card
        var fans = g.Fans ?? Array.Empty<NamedValue>();
        var keys = fans.Select(f => f.Name).ToHashSet();
        for (int i = Fans.Count - 1; i >= 0; i--) if (!keys.Contains(Fans[i].Key)) Fans.RemoveAt(i);
        foreach (var f in fans)
        {
            var tile = Fans.FirstOrDefault(x => x.Key == f.Name);
            if (tile is null) Fans.Add(tile = new FanTileViewModel(f.Name));
            tile.RpmText = Fmt.Rpm(f.Value);
        }
        HasFans = Fans.Count > 0;
    }

    private void Spec(string key, string? value, string? tooltip = null)
        => Specs.FirstOrDefault(s => s.LabelKey == key)?.Update(value, tooltip);
}
