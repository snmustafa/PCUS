using System.Globalization;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

public sealed class GpuCardViewModel : ObservableObject
{
    private readonly History _loadHistory = new(AppSettings.Current.HistoryPoints);
    private IReadOnlyList<GpuInfo> _infos = Array.Empty<GpuInfo>();
    private int _sensorsSeen;

    private bool _isPresent = true;
    private string _name = Loc.T("gpu_detecting");
    private string _partner = "";
    private string _temperatureText = Fmt.None;
    private Level _tempLevel = Level.Unknown;
    private string _hotSpotText = "";
    private double _load;
    private string _loadText = Fmt.None;
    private string _vramText = Fmt.None;
    private double _vramPercent;
    private string _clockText = Fmt.None;
    private string _powerText = Fmt.None;
    private string _fanText = Fmt.None;
    private double? _fanPercent;
    private int _fanCount = 2;
    private string _fanSource = "";
    private bool _isIntegrated;
    private string _driverText = "";

    /// <summary>If no graphics card is found, the card is hidden (no empty card is shown).</summary>
    public bool IsPresent { get => _isPresent; private set => Set(ref _isPresent, value); }
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Partner { get => _partner; private set => Set(ref _partner, value); }
    public string TemperatureText { get => _temperatureText; private set => Set(ref _temperatureText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }
    public string HotSpotText { get => _hotSpotText; private set => Set(ref _hotSpotText, value); }
    public double Load { get => _load; private set => Set(ref _load, value); }
    public string LoadText { get => _loadText; private set => Set(ref _loadText, value); }
    public string VramText { get => _vramText; private set => Set(ref _vramText, value); }
    public double VramPercent { get => _vramPercent; private set => Set(ref _vramPercent, value); }
    public string ClockText { get => _clockText; private set => Set(ref _clockText, value); }
    public string PowerText { get => _powerText; private set => Set(ref _powerText, value); }
    public string FanText { get => _fanText; private set => Set(ref _fanText, value); }
    /// <summary>Fan speed (%). Sets how fast the fans in the drawing spin; null if unknown.</summary>
    public double? FanPercent { get => _fanPercent; private set => Set(ref _fanPercent, value); }
    public int FanCount { get => _fanCount; private set => Set(ref _fanCount, value); }
    public string FanSource { get => _fanSource; private set => Set(ref _fanSource, value); }
    public bool IsIntegrated { get => _isIntegrated; private set => Set(ref _isIntegrated, value); }
    public string DriverText { get => _driverText; private set => Set(ref _driverText, value); }

    public History LoadHistory => _loadHistory;

    public void Apply(IReadOnlyList<GpuInfo> infos)
    {
        _infos = infos;
        var primary = infos.FirstOrDefault();
        if (primary?.Name is not null && _sensorsSeen == 0) Name = primary.Name;
    }

    public void Apply(IReadOnlyList<GpuSensors> gpus, bool sensorsAvailable)
    {
        var g = gpus.FirstOrDefault();
        if (g is null)
        {
            // No sensors, but Windows knows a graphics card: show it with static info
            var info = _infos.FirstOrDefault();
            IsPresent = info is not null || !sensorsAvailable;
            if (info?.Name is not null) Name = info.Name;
            Partner = info?.BoardPartner ?? "";
            TemperatureText = Fmt.NoData;
            TempLevel = Level.Unknown;
            FanText = PowerText = ClockText = VramText = Fmt.NoData;
            FanSource = Loc.T("sensor_data_fail");
            _loadHistory.Add(null);
            return;
        }

        IsPresent = true;
        _sensorsSeen++;
        var match = MatchInfo(g.Name);
        Name = g.Name;
        Partner = match?.BoardPartner is { } p && !p.Equals(g.Vendor, StringComparison.OrdinalIgnoreCase)
            ? p
            : match?.IsReferenceDesign == true && g.Vendor == "NVIDIA" ? "NVIDIA Founders Edition"
            : g.Vendor;
        DriverText = match?.DriverVersion is { } d ? Loc.F("driver_fmt", d) : "";
        IsIntegrated = g.IsIntegrated;

        var s = AppSettings.Current;
        TemperatureText = g.Temperature is null ? Fmt.NoData : Fmt.Temp(g.Temperature);
        TempLevel = Levels.FromTemp(g.Temperature, s.GpuTempWarn, s.GpuTempHot);
        HotSpotText = g.HotSpot is null ? "" : Loc.F("hotspot_fmt", Fmt.Temp(g.HotSpot));

        Load = g.Load ?? 0;
        LoadText = Fmt.Number(g.Load);
        ClockText = g.CoreClockMhz is null ? Fmt.NoData : Fmt.Mhz(g.CoreClockMhz);
        PowerText = g.PowerW is null ? Fmt.Unsupported : Fmt.Watt(g.PowerW);

        if (g.VramUsedMb is double used && g.VramTotalMb is double total && total > 0)
        {
            VramText = $"{Fmt.MegaBytes(used)} / {Fmt.MegaBytes(total)}";
            VramPercent = used / total * 100;
        }
        else
        {
            VramText = g.VramUsedMb is double u ? Fmt.MegaBytes(u) : Fmt.NoData;
            VramPercent = 0;
        }

        var fan = GpuBoardInfo.ResolveFanCount(g.Name, g.FanRpms.Count, match?.IsReferenceDesign == true, g.IsIntegrated);
        FanCount = fan.Count;
        FanSource = fan.Description;
        FanPercent = g.FanPercent;
        if (g.IsIntegrated)
        {
            FanText = Loc.T("fanless");
        }
        else if (g.FanRpms.Count > 0)
        {
            var rpm = g.FanRpms.Average();
            FanText = g.FanPercent is null ? Fmt.Rpm(rpm) : $"{Fmt.Rpm(rpm)} · {Fmt.Percent(g.FanPercent)}";
            // If no percentage is reported but the fans are stopped (0 RPM mode), the drawn fans stop too
            if (g.FanPercent is null && rpm == 0) FanPercent = 0;
        }
        else
        {
            FanText = g.FanPercent is null ? Fmt.Unsupported : Fmt.Percent(g.FanPercent);
        }

        _loadHistory.Add(g.Load);
    }

    private GpuInfo? MatchInfo(string sensorName)
    {
        var key = Normalize(sensorName);
        return _infos.FirstOrDefault(i => i.Name is not null && (Normalize(i.Name).Contains(key) || key.Contains(Normalize(i.Name))))
               ?? (_infos.Count == 1 ? _infos[0] : null);
    }

    internal static string Normalize(string s)
        => new string(s.ToLowerInvariant().Replace("(tm)", "").Replace("(r)", "").Where(char.IsLetterOrDigit).ToArray())
            .Replace("nvidia", "").Replace("amd", "").Replace("intel", "");
}
