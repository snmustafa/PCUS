using System.Collections.ObjectModel;
using System.Globalization;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.ViewModels;

public sealed class RamModuleViewModel
{
    public required string Brand { get; init; }
    public required string Capacity { get; init; }
    public required string Slot { get; init; }
    public required string Detail { get; init; }
}

public sealed class RamCardViewModel : ObservableObject
{
    private readonly History _history = new(60);
    private readonly History _longHistory = new(AppSettings.Current.HistoryPoints);

    private string _totalText = Fmt.None;
    private string _usedText = Fmt.None;
    private string _freeText = Fmt.None;
    private double _percent;
    private string _percentText = Fmt.None;
    private Level _level = Level.Unknown;
    private string _typeText = Fmt.None;
    private string _speedText = Fmt.None;
    private string _slotsText = Fmt.None;
    private string _brandText = "";
    private string _subtitle = Loc.T("ram_detecting");
    private double[] _usageHistory = Array.Empty<double>();

    public string TotalText { get => _totalText; private set => Set(ref _totalText, value); }
    public string UsedText { get => _usedText; private set => Set(ref _usedText, value); }
    public string FreeText { get => _freeText; private set => Set(ref _freeText, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string PercentText { get => _percentText; private set => Set(ref _percentText, value); }
    public Level Level { get => _level; private set => Set(ref _level, value); }
    public string TypeText { get => _typeText; private set => Set(ref _typeText, value); }
    public string SpeedText { get => _speedText; private set => Set(ref _speedText, value); }
    public string SlotsText { get => _slotsText; private set => Set(ref _slotsText, value); }
    public string BrandText { get => _brandText; private set => Set(ref _brandText, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public double[] UsageHistory { get => _usageHistory; private set => Set(ref _usageHistory, value); }

    /// <summary>
    /// CL latency isn't available through Windows' standard interfaces (WMI/SMBIOS);
    /// it requires reading SPD. Instead of showing a made-up value, the status is stated clearly.
    /// </summary>
    public string LatencyText => Loc.T("ram_cl_na");

    public ObservableCollection<RamModuleViewModel> Modules { get; } = new();

    public History LongHistory => _longHistory;

    public void Apply(MemoryInfo info)
    {
        Modules.Clear();
        foreach (var m in info.Modules)
        {
            Modules.Add(new RamModuleViewModel
            {
                Brand = m.Manufacturer ?? Loc.T("brand_unknown"),
                Capacity = m.CapacityBytes is double c ? Fmt.Bytes(c) : Fmt.None,
                Slot = SlotName(m.Slot),
                Detail = m.PartNumber ?? "",
            });
        }

        TypeText = info.Type ?? Fmt.NoData;
        SpeedText = info.SpeedMts is int mts
            ? string.Format(Loc.Culture, "{0} MT/s", mts)
            : Fmt.NoData;

        var used = info.Modules.Count;
        SlotsText = info.SlotCount is int slots ? Loc.F("slots_fmt", used, slots) : Loc.F("modules_fmt", used);

        var brands = info.Modules.Select(m => m.Manufacturer).Where(b => b is not null).Distinct().ToList();
        BrandText = brands.Count switch
        {
            0 => Loc.T("brand_none"),
            1 => brands[0]!,
            _ => Loc.F("brand_mixed", string.Join(", ", brands)),
        };

        var total = info.Modules.Sum(m => m.CapacityBytes ?? 0);
        Subtitle = total > 0
            ? Loc.F("ram_subtitle", Fmt.Bytes(total), used) + (info.Type is null ? "" : " · " + info.Type)
            : Loc.T("ram_modules_fail");
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(SpeedTooltip));
    }

    /// <summary>Real clock frequency (MHz) of an MT/s value — on DDR the data rate is twice the clock.</summary>
    public string SpeedTooltip => Loc.T("ram_speed_tip");

    public void Apply(MemorySensors s)
    {
        if (s.TotalBytes is double total && s.AvailableBytes is double avail)
        {
            TotalText = Fmt.Bytes(total);
            UsedText = Fmt.Bytes(total - avail);
            FreeText = Fmt.Bytes(avail);
        }
        Percent = s.Load ?? 0;
        PercentText = Fmt.Number(s.Load);
        Level = Levels.FromUsage(s.Load);

        _history.Add(s.Load);
        _longHistory.Add(s.Load);
        UsageHistory = _history.ToArray();
    }

    private static string SlotName(string? raw)
    {
        if (raw is null) return "Slot ?";
        // "DIMM_A2", "ChannelA-DIMM1", "Controller0-ChannelA-DIMM0" → short, readable form
        var s = raw.Replace("Controller0-", "").Replace("Controller1-", "").Replace("Channel", Loc.T("channel") + " ");
        return s.Length > 14 ? s[^14..] : s;
    }
}
