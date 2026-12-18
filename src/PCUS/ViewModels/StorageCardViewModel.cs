using System.Collections.ObjectModel;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.ViewModels;

/// <summary>Size/free space info of a drive letter (read in the background).</summary>
public sealed record VolumeUsage(char Letter, double TotalBytes, double FreeBytes);

public sealed class DiskItemViewModel : ObservableObject
{
    private string _usageText = Fmt.None;
    private double _usedPercent;
    private bool _hasUsage;
    private Level _usageLevel = Level.Unknown;
    private string _healthText = Loc.T("smart_na");
    private Level _healthLevel = Level.Unknown;
    private double? _healthPercent;
    private string _temperatureText = Fmt.None;
    private Level _tempLevel = Level.Unknown;

    public DiskItemViewModel(DiskInfo info)
    {
        Info = info;
        Model = Fmt.Or(info.Model, Loc.T("disk_unknown"));
        MediaText = info.Media switch { DiskMedia.Ssd => "SSD", DiskMedia.Hdd => "HDD", _ => Loc.T("media_disk") };
        BusText = info.Bus is null ? Loc.T("bus_unknown") : info.Bus == "Virtual" ? Loc.T("bus_virtual") : info.Bus;
        LettersText = info.DriveLetters.Count > 0
            ? string.Join("  ", info.DriveLetters.Select(l => l + ":"))
            : Loc.T("no_letter");
        SizeText = Fmt.Bytes(info.SizeBytes);
    }

    public DiskInfo Info { get; }
    public string Model { get; }
    public string MediaText { get; }
    public bool IsSsd => Info.Media == DiskMedia.Ssd;
    public string BusText { get; }
    public string LettersText { get; }
    public string SizeText { get; }

    public string UsageText { get => _usageText; private set => Set(ref _usageText, value); }
    public double UsedPercent { get => _usedPercent; private set => Set(ref _usedPercent, value); }
    public bool HasUsage { get => _hasUsage; private set => Set(ref _hasUsage, value); }
    public Level UsageLevel { get => _usageLevel; private set => Set(ref _usageLevel, value); }
    public string HealthText { get => _healthText; private set => Set(ref _healthText, value); }
    public Level HealthLevel { get => _healthLevel; private set => Set(ref _healthLevel, value); }
    public double? HealthPercent { get => _healthPercent; private set => Set(ref _healthPercent, value); }
    public string TemperatureText { get => _temperatureText; private set => Set(ref _temperatureText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }

    public void ApplyUsage(IReadOnlyDictionary<char, VolumeUsage> volumes)
    {
        double total = 0, free = 0;
        foreach (var letter in Info.DriveLetters)
        {
            if (!volumes.TryGetValue(letter, out var v)) continue;
            total += v.TotalBytes;
            free += v.FreeBytes;
        }

        if (total <= 0)
        {
            HasUsage = false;
            UsageText = Info.DriveLetters.Count == 0 ? Loc.F("no_partition", SizeText) : Fmt.NoData;
            return;
        }

        HasUsage = true;
        UsedPercent = (total - free) / total * 100;
        UsageLevel = Levels.FromUsage(UsedPercent);
        UsageText = Loc.F("usage_fmt", Fmt.Bytes(total - free), Fmt.Bytes(total), Fmt.Bytes(free));
    }

    public void ApplySensors(StorageSensors? s)
    {
        if (s?.HealthPercent is double h)
        {
            HealthPercent = h;
            HealthLevel = Levels.FromHealth(h);
            HealthText = Loc.F("health_fmt", Fmt.Percent(h));
        }
        else if (Info.Media == DiskMedia.Hdd && Info.HealthStatus is not null)
        {
            // For HDDs, Windows' SMART-based status assessment is shown instead of a percentage
            HealthPercent = null;
            HealthLevel = Info.HealthStatus == "Healthy" ? Level.Good : Info.HealthStatus == "Warning" ? Level.Warning : Level.Critical;
            HealthText = Loc.T("hs_" + Info.HealthStatus.ToLowerInvariant());
        }
        else
        {
            HealthPercent = null;
            HealthLevel = Level.Unknown;
            HealthText = Loc.T("smart_na");
        }

        TemperatureText = s?.Temperature is null ? Fmt.None : Fmt.Temp(s.Temperature);
        var st = AppSettings.Current;
        TempLevel = Levels.FromTemp(s?.Temperature, st.DiskTempWarn, st.DiskTempHot);
    }
}

public sealed class StorageCardViewModel : ObservableObject
{
    private string _subtitle = Loc.T("storage_detecting");
    private string _countText = "";

    public ObservableCollection<DiskItemViewModel> Disks { get; } = new();
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public string CountText { get => _countText; private set => Set(ref _countText, value); }

    public void Apply(IReadOnlyList<DiskInfo> disks)
    {
        Disks.Clear();
        foreach (var d in disks) Disks.Add(new DiskItemViewModel(d));

        var total = disks.Sum(d => d.SizeBytes ?? 0);
        var ssd = disks.Count(d => d.Media == DiskMedia.Ssd);
        var hdd = disks.Count(d => d.Media == DiskMedia.Hdd);
        var parts = new List<string> { Loc.F("disks_n", disks.Count) };
        if (ssd > 0) parts.Add($"{ssd} SSD");
        if (hdd > 0) parts.Add($"{hdd} HDD");
        if (total > 0) parts.Add(Loc.F("total_fmt", Fmt.Bytes(total)));
        Subtitle = disks.Count == 0 ? Loc.T("storage_none") : string.Join(" · ", parts);
        CountText = Loc.F("drives_badge", disks.Count);
    }

    private IReadOnlyDictionary<char, VolumeUsage>? _lastVolumes;

    public void Apply(IReadOnlyList<StorageSensors> sensors, IReadOnlyDictionary<char, VolumeUsage>? volumes)
    {
        volumes ??= Disks.Any(d => !d.HasUsage) ? _lastVolumes : null;
        if (volumes is not null) _lastVolumes = volumes;
        foreach (var disk in Disks)
        {
            disk.ApplySensors(Match(disk.Info, sensors));
            if (volumes is not null) disk.ApplyUsage(volumes);
        }
    }

    /// <summary>Matches LibreHardwareMonitor disks to Windows disk numbers: model name first, then disk order.</summary>
    internal static StorageSensors? Match(DiskInfo disk, IReadOnlyList<StorageSensors> sensors)
    {
        if (sensors.Count == 0) return null;
        var key = Key(disk.Model);
        if (key.Length > 0)
        {
            var byName = sensors.Where(s => { var k = Key(s.Name); return k.Length > 0 && (k.Contains(key) || key.Contains(k)); }).ToList();
            if (byName.Count == 1) return byName[0];
            if (byName.Count > 1)
            {
                // Several disks of the same model: distinguish by the index in the identifier
                var byIndex = byName.FirstOrDefault(s => IndexOf(s.Identifier) == disk.Number);
                if (byIndex is not null) return byIndex;
            }
        }
        return null;
    }

    private static string Key(string? s)
        => s is null ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static int? IndexOf(string identifier)
    {
        var last = identifier.TrimEnd('/').Split('/').LastOrDefault();
        return int.TryParse(last, out var n) ? n : null;
    }
}
