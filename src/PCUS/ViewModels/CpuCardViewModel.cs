using System.Globalization;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

public sealed class CpuCardViewModel : ObservableObject
{
    private readonly History _tempHistory = new(60);
    private readonly History _loadHistory = new(AppSettings.Current.HistoryPoints);

    private string _name = Loc.T("cpu_detecting");
    private string _manufacturer = "";
    private string _temperatureText = Fmt.None;
    private Level _tempLevel = Level.Unknown;
    private string _tempLabel = Loc.T("waiting");
    private double _load;
    private string _loadText = Fmt.None;
    private string _clockText = Fmt.None;
    private string _coresText = Fmt.None;
    private string _powerText = Fmt.None;
    private double[] _tempHistoryValues = Array.Empty<double>();
    private string _coolerTitle = Loc.T("detecting");
    private string _coolerDetail = "";
    private CoolerKind _coolerKind = CoolerKind.Unknown;
    private string _specLine = "";
    private bool _hasTemperature = true;

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Manufacturer { get => _manufacturer; private set => Set(ref _manufacturer, value); }
    public string TemperatureText { get => _temperatureText; private set => Set(ref _temperatureText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }
    public string TempLabel { get => _tempLabel; private set => Set(ref _tempLabel, value); }
    public bool HasTemperature { get => _hasTemperature; private set => Set(ref _hasTemperature, value); }
    public double Load { get => _load; private set => Set(ref _load, value); }
    public string LoadText { get => _loadText; private set => Set(ref _loadText, value); }
    public string ClockText { get => _clockText; private set => Set(ref _clockText, value); }
    public string CoresText { get => _coresText; private set => Set(ref _coresText, value); }
    public string PowerText { get => _powerText; private set => Set(ref _powerText, value); }
    public double[] TempHistory { get => _tempHistoryValues; private set => Set(ref _tempHistoryValues, value); }
    public string CoolerTitle { get => _coolerTitle; private set => Set(ref _coolerTitle, value); }
    public string CoolerDetail { get => _coolerDetail; private set => Set(ref _coolerDetail, value); }
    public CoolerKind CoolerKind { get => _coolerKind; private set => Set(ref _coolerKind, value); }
    public string SpecLine { get => _specLine; private set => Set(ref _specLine, value); }

    /// <summary>Usage history (kept for the detail page).</summary>
    public History LoadHistory => _loadHistory;

    private CpuInfo? _info;

    public void Apply(CpuInfo info)
    {
        _info = info;
        if (info.Name is not null) Name = info.Name;
        Manufacturer = VendorShort(info.Manufacturer, info.Name);
        CoresText = info.Cores is not null && info.Threads is not null
            ? $"{info.Cores} / {info.Threads}"
            : Fmt.NoData;

        var parts = new List<string>();
        if (info.Socket is not null) parts.Add(info.Socket);
        if (info.L3CacheKb is int l3) parts.Add($"L3 {FormatCache(l3)}");
        else if (info.L2CacheKb is int l2) parts.Add($"L2 {FormatCache(l2)}");
        if (info.BaseClockMhz is double b) parts.Add(Loc.F("spec_base", Fmt.Ghz(b)));
        if (info.Cores is int c) parts.Add(Loc.F("spec_cores", c));
        SpecLine = parts.Count > 0 ? string.Join("  ·  ", parts) : Loc.T("cpu_specs_fail");
    }

    public void Apply(CpuSensors? s, CoolerResult cooler)
    {
        CoolerTitle = cooler.Title;
        CoolerDetail = cooler.Detail;
        CoolerKind = cooler.Kind;

        if (s is null)
        {
            TemperatureText = Fmt.NoData;
            TempLabel = Loc.T("cpu_no_sensor");
            HasTemperature = false;
            _tempHistory.Add(null);
            _loadHistory.Add(null);
            return;
        }

        if (_info?.Name is null) Name = s.Name;

        var settings = AppSettings.Current;
        HasTemperature = s.Temperature is not null;
        TemperatureText = s.Temperature is null ? Fmt.NoData : Fmt.Temp(s.Temperature);
        TempLevel = Levels.FromTemp(s.Temperature, settings.CpuTempWarn, settings.CpuTempHot);
        TempLabel = s.Temperature is null ? Loc.T("unreadable") : Levels.TempLabel(TempLevel);

        Load = s.Load ?? 0;
        LoadText = Fmt.Number(s.Load);
        ClockText = s.ClockMhz is null ? Fmt.NoData : Fmt.Ghz(s.ClockMhz);
        PowerText = s.PowerW is null ? Fmt.Unsupported : Fmt.Watt(s.PowerW);

        _tempHistory.Add(s.Temperature);
        _loadHistory.Add(s.Load);
        TempHistory = _tempHistory.ToArray();
    }

    private static string FormatCache(int kb) => kb >= 1024 ? string.Format(Loc.Culture, "{0:0.#} MB", kb / 1024.0) : $"{kb} KB";

    private static string VendorShort(string? manufacturer, string? name)
    {
        var text = (manufacturer ?? "") + " " + (name ?? "");
        if (text.Contains("AMD", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "INTEL";
        if (text.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase)) return "QUALCOMM";
        return "";
    }
}
