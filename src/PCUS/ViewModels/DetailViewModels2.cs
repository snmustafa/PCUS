using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>Generic list item with name + value + status color (sensor, slot, technology, etc.).</summary>
public sealed class ValueRow : ObservableObject
{
    private string _name;
    private string _value = Fmt.None;
    private Level _level = Level.Unknown;
    private string? _detail;

    public ValueRow(string key, string name)
    {
        Key = key;
        _name = name;
    }

    public string Key { get; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
    public Level Level { get => _level; set => Set(ref _level, value); }
    public string? Detail { get => _detail; set => Set(ref _detail, value); }
}

internal static class Rows
{
    /// <summary>Syncs the collection in place (recreating it every second causes flicker).</summary>
    public static void Sync<T>(ObservableCollection<ValueRow> target, IEnumerable<T> source, Func<T, string> key,
                               Func<T, string> name, Action<ValueRow, T> apply)
    {
        var items = source.ToList();
        var keys = items.Select(key).ToHashSet();
        for (int i = target.Count - 1; i >= 0; i--)
            if (!keys.Contains(target[i].Key)) target.RemoveAt(i);
        int index = 0;
        foreach (var item in items)
        {
            var k = key(item);
            var row = target.FirstOrDefault(r => r.Key == k);
            if (row is null)
            {
                row = new ValueRow(k, name(item));
                target.Insert(Math.Min(index, target.Count), row);
            }
            else row.Name = name(item);
            apply(row, item);
            index++;
        }
    }

    public static string Speed(double? bytesPerSec)
    {
        if (bytesPerSec is null) return Fmt.None;
        double v = bytesPerSec.Value;
        if (v >= 1024 * 1024 * 1024) return string.Format(Loc.Culture, "{0:0.00} GB/s", v / (1024d * 1024 * 1024));
        if (v >= 1024 * 1024) return string.Format(Loc.Culture, "{0:0.0} MB/s", v / (1024d * 1024));
        return string.Format(Loc.Culture, "{0:0} KB/s", v / 1024d);
    }
}

// ═════════════════════════════════════════════════════════════════════════════
//  RAM
// ═════════════════════════════════════════════════════════════════════════════

public sealed class RamSlotViewModel
{
    public required string Slot { get; init; }
    public required bool IsEmpty { get; init; }
    public string Brand { get; init; } = "";
    public string Capacity { get; init; } = "";
    public string Part { get; init; } = "";
    public string Speed { get; init; } = "";
    public string Type { get; init; } = "";
}

public sealed class RamDetailViewModel : DetailViewModelBase
{
    private readonly History _usage = new(HistoryCapacity);
    private string _title = Loc.T("ram_detecting");
    private string _subtitle = "";
    private double _percent;
    private string _percentText = Fmt.None;
    private Level _level = Level.Unknown;
    private string _usedText = Fmt.None;
    private string _freeText = Fmt.None;
    private string _totalText = Fmt.None;
    private string _commitText = Fmt.None;
    private double _commitPercent;
    private double[] _usageHistory = Array.Empty<double>();

    public RamDetailViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui)
    {
        foreach (var k in new[] { "sp_total", "sp_mem_type", "sp_speed", "sp_clock", "sp_channels", "sp_modules", "sp_slots", "sp_brands", "sp_latency" })
            Specs.Add(new SpecItem(k));
    }

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public string PercentText { get => _percentText; private set => Set(ref _percentText, value); }
    public Level Level { get => _level; private set => Set(ref _level, value); }
    public string UsedText { get => _usedText; private set => Set(ref _usedText, value); }
    public string FreeText { get => _freeText; private set => Set(ref _freeText, value); }
    public string TotalText { get => _totalText; private set => Set(ref _totalText, value); }
    public string CommitText { get => _commitText; private set => Set(ref _commitText, value); }
    public double CommitPercent { get => _commitPercent; private set => Set(ref _commitPercent, value); }
    public double[] UsageHistory { get => _usageHistory; private set => Set(ref _usageHistory, value); }
    public int Capacity => HistoryCapacity;

    public ObservableCollection<SpecItem> Specs { get; } = new();
    public ObservableCollection<RamSlotViewModel> Slots { get; } = new();

    protected override void OnStatic(StaticSystemInfo info)
    {
        var m = info.Memory;
        double total = m.Modules.Sum(x => x.CapacityBytes ?? 0);
        Title = total > 0 ? Fmt.Bytes(total) + (m.Type is null ? "" : " " + m.Type) : Loc.T("nav_ram");
        var parts = new List<string> { Loc.F("modules_fmt", m.Modules.Count) };
        if (m.SpeedMts is int sp) parts.Add($"{sp} MT/s");
        var channel = ChannelMode(m.Modules);
        if (channel is not null) parts.Add(channel);
        Subtitle = string.Join("  ·  ", parts);

        Spec("sp_total", total > 0 ? Fmt.Bytes(total) : null);
        Spec("sp_mem_type", m.Type);
        Spec("sp_speed", m.SpeedMts is int s ? $"{s} MT/s" : null, Loc.T("ram_speed_tip"));
        Spec("sp_clock", m.SpeedMts is int c ? $"{c / 2} MHz" : null, Loc.T("ram_speed_tip"));
        Spec("sp_channels", channel, channel is null ? null : Loc.T("channel_tip"));
        Spec("sp_modules", m.Modules.Count.ToString());
        Spec("sp_slots", m.SlotCount is int sl ? Loc.F("slots_fmt", m.Modules.Count, sl) : null);
        var brands = m.Modules.Select(x => x.Manufacturer).Where(b => b is not null).Distinct().ToList();
        Spec("sp_brands", brands.Count > 0 ? string.Join(", ", brands) : null);
        Spec("sp_latency", null, Loc.T("ram_cl_tip"));
        foreach (var x in Specs) x.RefreshLabel();

        Slots.Clear();
        foreach (var mod in m.Modules)
        {
            Slots.Add(new RamSlotViewModel
            {
                Slot = mod.Slot ?? "?",
                IsEmpty = false,
                Brand = mod.Manufacturer ?? Loc.T("brand_unknown"),
                Capacity = mod.CapacityBytes is double cap ? Fmt.Bytes(cap) : Fmt.None,
                Part = mod.PartNumber ?? "",
                Speed = mod.SpeedMts is int ms ? $"{ms} MT/s" : "",
                Type = mod.Type ?? "",
            });
        }
        // Empty slots (if the total slot count is known): real information, not fake modules
        if (m.SlotCount is int slotCount)
            for (int i = m.Modules.Count; i < slotCount; i++)
                Slots.Add(new RamSlotViewModel { Slot = Loc.T("slot_empty"), IsEmpty = true });
    }

    /// <summary>Derives the channel layout from the modules' slot names (e.g. DIMM_A2 + DIMM_B2 → dual channel).</summary>
    private static string? ChannelMode(IReadOnlyList<MemoryModule> modules)
    {
        if (modules.Count == 1) return Loc.T("ch_single");
        var channels = new HashSet<string>();
        foreach (var mod in modules)
        {
            var slot = mod.Slot ?? "";
            var m = Regex.Match(slot, @"Channel\s*([A-H])|(?:DIMM|DDR\d?)[_\s-]?([A-H])\d|^([A-H])\d$|Controller(\d).*?DIMM", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            channels.Add((m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value).ToUpperInvariant());
        }
        return channels.Count switch
        {
            1 => Loc.T("ch_single"),
            2 => Loc.T("ch_dual"),
            3 => Loc.T("ch_triple"),
            4 => Loc.T("ch_quad"),
            _ => null,
        };
    }

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var m = snap.Memory;
        _usage.Add(m.Load);
        UsageHistory = _usage.ToArray();
        Percent = m.Load ?? 0;
        PercentText = Fmt.Number(m.Load);
        Level = Levels.FromUsage(m.Load);
        if (m.TotalBytes is double total && m.AvailableBytes is double avail)
        {
            UsedText = Fmt.Bytes(total - avail);
            FreeText = Fmt.Bytes(avail);
            TotalText = Fmt.Bytes(total);
        }
        if (m.CommitTotalBytes is double ct && m.CommitAvailableBytes is double ca && ct > 0)
        {
            CommitText = $"{Fmt.Bytes(ct - ca)} / {Fmt.Bytes(ct)}";
            CommitPercent = (ct - ca) / ct * 100;
        }
    }

    private void Spec(string key, string? value, string? tooltip = null)
        => Specs.FirstOrDefault(s => s.LabelKey == key)?.Update(value, tooltip);
}

// ═════════════════════════════════════════════════════════════════════════════
//  STORAGE
// ═════════════════════════════════════════════════════════════════════════════

public sealed class DiskDetailItem : ObservableObject
{
    private readonly History _read = new(AppSettings.Current.HistoryPoints);
    private readonly History _write = new(AppSettings.Current.HistoryPoints);
    private double[] _readHistory = Array.Empty<double>();
    private double[] _writeHistory = Array.Empty<double>();
    private string _readText = Fmt.None;
    private string _writeText = Fmt.None;
    private string _usageText = Fmt.None;
    private double _usedPercent;
    private bool _hasUsage;
    private string _healthText = Loc.T("smart_na");
    private Level _healthLevel = Level.Unknown;
    private string _tempText = Fmt.None;
    private Level _tempLevel = Level.Unknown;
    private bool _hasSensors;

    public DiskDetailItem(DiskInfo info)
    {
        Info = info;
        var card = new DiskItemViewModel(info);
        Model = card.Model;
        MediaText = card.MediaText;
        BusText = card.BusText;
        LettersText = card.LettersText;
        SizeText = card.SizeText;
        IsSsd = card.IsSsd;

        var r = info.Reliability;
        void Spec(string k, string? v, string? tip = null) { var s = new SpecItem(k); s.Update(v, tip); Specs.Add(s); }
        Spec("sp_model", info.Model);
        Spec("sp_disk_type", MediaText);
        Spec("sp_interface", info.Bus is null ? null : BusText);
        Spec("sp_capacity", SizeText);
        Spec("sp_power_on", r?.PowerOnHours is double h ? Loc.F("hours_fmt", h.ToString("N0", Loc.Culture), (h / 24).ToString("N0", Loc.Culture)) : null);
        Spec("sp_wear", r?.WearPercent is double w ? Fmt.Percent(w) : null, Loc.T("wear_tip"));
        Spec("sp_read_errors", r?.ReadErrors is double re ? re.ToString("N0", Loc.Culture) : null);
        Spec("sp_write_errors", r?.WriteErrors is double we ? we.ToString("N0", Loc.Culture) : null);
        Spec("sp_start_stop", r?.StartStopCycles is double ss ? ss.ToString("N0", Loc.Culture) : null);
        Spec("sp_win_health", info.HealthStatus is null ? null : Loc.T("hs_" + info.HealthStatus.ToLowerInvariant()));
    }

    public DiskInfo Info { get; }
    public string Model { get; }
    public string MediaText { get; }
    public string BusText { get; }
    public string LettersText { get; }
    public string SizeText { get; }
    public bool IsSsd { get; }

    public ObservableCollection<SpecItem> Specs { get; } = new();
    public ObservableCollection<ValueRow> Partitions { get; } = new();
    public ObservableCollection<ValueRow> SmartRows { get; } = new();

    public double[] ReadHistory { get => _readHistory; private set => Set(ref _readHistory, value); }
    public double[] WriteHistory { get => _writeHistory; private set => Set(ref _writeHistory, value); }
    public int Capacity => AppSettings.Current.HistoryPoints;
    public string ReadText { get => _readText; private set => Set(ref _readText, value); }
    public string WriteText { get => _writeText; private set => Set(ref _writeText, value); }
    public string UsageText { get => _usageText; private set => Set(ref _usageText, value); }
    public double UsedPercent { get => _usedPercent; private set => Set(ref _usedPercent, value); }
    public bool HasUsage { get => _hasUsage; private set => Set(ref _hasUsage, value); }
    public string HealthText { get => _healthText; private set => Set(ref _healthText, value); }
    public Level HealthLevel { get => _healthLevel; private set => Set(ref _healthLevel, value); }
    public string TempText { get => _tempText; private set => Set(ref _tempText, value); }
    public Level TempLevel { get => _tempLevel; private set => Set(ref _tempLevel, value); }
    public bool HasSensors { get => _hasSensors; private set => Set(ref _hasSensors, value); }

    public void Apply(StorageSensors? s, IReadOnlyDictionary<char, VolumeDetail>? volumes)
    {
        // Speed charts in MB/s
        _read.Add(s?.ReadBytesPerSec is double r ? r / (1024 * 1024) : null);
        _write.Add(s?.WriteBytesPerSec is double w ? w / (1024 * 1024) : null);
        ReadHistory = _read.ToArray();
        WriteHistory = _write.ToArray();
        ReadText = s?.ReadBytesPerSec is null ? Fmt.Unsupported : Rows.Speed(s.ReadBytesPerSec);
        WriteText = s?.WriteBytesPerSec is null ? Fmt.Unsupported : Rows.Speed(s.WriteBytesPerSec);

        var card = new DiskItemViewModel(Info);
        card.ApplySensors(s);
        HealthText = card.HealthText;
        HealthLevel = card.HealthLevel;
        TempText = card.TemperatureText;
        TempLevel = card.TempLevel;

        // SMART / sensor table: values the device actually reports (speed sensors are in the charts)
        var readings = (s?.All ?? Array.Empty<SensorReading>()).Where(x => x.Type != "Throughput").ToList();
        Rows.Sync(SmartRows, readings, x => x.Type + "|" + x.Name, x => x.Name, (row, x) => row.Value = FormatReading(x));
        HasSensors = SmartRows.Count > 0;

        if (volumes is not null) ApplyVolumes(volumes);
    }

    private void ApplyVolumes(IReadOnlyDictionary<char, VolumeDetail> volumes)
    {
        double total = 0, free = 0;
        var parts = Info.Partitions ?? Array.Empty<PartitionInfo>();
        Rows.Sync(Partitions, parts, p => p.Letter?.ToString() ?? (p.Kind + p.SizeBytes),
            p => p.Letter is char l ? l + ":" : Loc.T("part_" + (p.Kind ?? "other")),
            (row, p) =>
            {
                if (p.Letter is char l && volumes.TryGetValue(l, out var v))
                {
                    total += v.TotalBytes;
                    free += v.FreeBytes;
                    row.Value = Loc.F("part_usage", Fmt.Bytes(v.TotalBytes - v.FreeBytes), Fmt.Bytes(v.TotalBytes));
                    row.Detail = string.Join("  ·  ", new[] { v.Label, v.FileSystem }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    var pct = v.TotalBytes > 0 ? (v.TotalBytes - v.FreeBytes) / v.TotalBytes * 100 : 0;
                    row.Level = Levels.FromUsage(pct);
                }
                else
                {
                    row.Value = Fmt.Bytes(p.SizeBytes);
                    row.Detail = p.Letter is null ? Loc.T("part_hidden") : Fmt.NoData;
                    row.Level = Level.Unknown;
                }
            });

        HasUsage = total > 0;
        if (total > 0)
        {
            UsedPercent = (total - free) / total * 100;
            UsageText = Loc.F("usage_fmt", Fmt.Bytes(total - free), Fmt.Bytes(total), Fmt.Bytes(free));
        }
        else UsageText = Loc.T("no_volume");
    }

    private static string FormatReading(SensorReading x) => x.Type switch
    {
        "Temperature" => Fmt.Temp(x.Value),
        "Level" or "Load" => Fmt.Percent(x.Value),
        "Data" => string.Format(Loc.Culture, "{0:N0} GB", x.Value),
        "SmallData" => string.Format(Loc.Culture, "{0:N0} MB", x.Value),
        _ => string.Format(Loc.Culture, "{0:N0}", x.Value),
    };
}

/// <summary>Detailed info of a drive letter (read in the background).</summary>
public sealed record VolumeDetail(char Letter, double TotalBytes, double FreeBytes, string? Label, string? FileSystem);

public sealed class StorageDetailViewModel : DetailViewModelBase
{
    private volatile IReadOnlyDictionary<char, VolumeDetail>? _volumes;
    private int _tick;
    private string _subtitle = "";

    public StorageDetailViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui)
    {
        // Disk space is read in the background (so a BitLocker/offline drive doesn't freeze the UI)
        service.SnapshotReady += _ =>
        {
            if (Static is null || _tick++ % 5 != 0) return;
            _volumes = ReadVolumes(Static.Disks.SelectMany(d => d.DriveLetters));
        };
    }

    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public ObservableCollection<DiskDetailItem> Disks { get; } = new();
    /// <summary>Full width with one disk, two columns side by side with more.</summary>
    public int DiskColumns => Disks.Count >= 2 ? 2 : 1;

    protected override void OnStatic(StaticSystemInfo info)
    {
        Disks.Clear();
        foreach (var d in info.Disks) Disks.Add(new DiskDetailItem(d));
        OnPropertyChanged(nameof(DiskColumns));
        var card = new StorageCardViewModel();
        card.Apply(info.Disks);
        Subtitle = card.Subtitle;
    }

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var volumes = _volumes;
        foreach (var disk in Disks)
            disk.Apply(StorageCardViewModel.Match(disk.Info, snap.Storage), volumes);
    }

    private static Dictionary<char, VolumeDetail> ReadVolumes(IEnumerable<char> letters)
    {
        var result = new Dictionary<char, VolumeDetail>();
        foreach (var letter in letters.Distinct())
        {
            try
            {
                var d = new DriveInfo(letter + @":\");
                if (!d.IsReady) continue;
                result[letter] = new VolumeDetail(letter, d.TotalSize, d.TotalFreeSpace, d.VolumeLabel, d.DriveFormat);
            }
            catch { /* locked or inaccessible partition */ }
        }
        return result;
    }
}

// ═════════════════════════════════════════════════════════════════════════════
//  MOTHERBOARD
// ═════════════════════════════════════════════════════════════════════════════

public sealed class BoardDetailViewModel : DetailViewModelBase
{
    private string _title = Loc.T("board_detecting");
    private string _subtitle = "";
    private int _slotCount = 4;
    private int _usedSlots;
    private bool _hasTemps, _hasFans, _hasVolts, _hasSlots, _hasPorts;

    public BoardDetailViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui)
    {
        foreach (var k in new[] { "sp_vendor", "sp_model", "sp_chipset", "sp_socket", "sp_bios_vendor", "sp_bios_ver", "sp_bios_date", "sp_mem_type", "sp_ram_slots", "sp_superio" })
            Specs.Add(new SpecItem(k));
    }

    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }
    public int SlotCount { get => _slotCount; private set => Set(ref _slotCount, value); }
    public int UsedSlots { get => _usedSlots; private set => Set(ref _usedSlots, value); }
    public bool HasTemps { get => _hasTemps; private set => Set(ref _hasTemps, value); }
    public bool HasFans { get => _hasFans; private set => Set(ref _hasFans, value); }
    public bool HasVolts { get => _hasVolts; private set => Set(ref _hasVolts, value); }
    public bool HasSlots { get => _hasSlots; private set => Set(ref _hasSlots, value); }
    public bool HasPorts { get => _hasPorts; private set => Set(ref _hasPorts, value); }

    public ObservableCollection<SpecItem> Specs { get; } = new();
    public ObservableCollection<ValueRow> Technologies { get; } = new();
    public ObservableCollection<ValueRow> ExpansionSlots { get; } = new();
    public ObservableCollection<ValueRow> Ports { get; } = new();
    public ObservableCollection<ValueRow> Temperatures { get; } = new();
    public ObservableCollection<ValueRow> Fans { get; } = new();
    public ObservableCollection<ValueRow> Voltages { get; } = new();
    public ObservableCollection<ValueRow> UsbDevices { get; } = new();
    private int _usbPorts;
    private int _usbUsed;
    public int UsbPorts { get => _usbPorts; private set => Set(ref _usbPorts, value); }
    public int UsbUsed { get => _usbUsed; private set => Set(ref _usbUsed, value); }
    public string UsbTitle => Loc.F("usb_title", UsbDevices.Count);

    protected override void OnStatic(StaticSystemInfo info)
    {
        var b = info.Board;
        UsbPorts = b.UsbPortCount ?? 0;
        Title = b.Product ?? Loc.T("model_na");
        Subtitle = string.Join("  ·  ", new[] { b.Manufacturer, b.Chipset, info.Cpu.Socket }.Where(x => x is not null));
        var src = b.ChipsetSource switch { "driver" => Loc.T("src_driver"), "model" => Loc.T("src_model"), _ => null };

        Spec("sp_vendor", b.Manufacturer);
        Spec("sp_model", b.Product);
        Spec("sp_chipset", b.Chipset, src is null ? null : Loc.F("source_fmt", src));
        Spec("sp_socket", info.Cpu.Socket);
        Spec("sp_bios_vendor", b.BiosVendor);
        Spec("sp_bios_ver", b.BiosVersion);
        Spec("sp_bios_date", b.BiosDate?.ToString("dd.MM.yyyy"));
        Spec("sp_mem_type", info.Memory.Type, Loc.T("board_ram_tip"));
        Spec("sp_ram_slots", info.Memory.SlotCount is int s ? Loc.F("slots_fmt", info.Memory.Modules.Count, s) : null);
        foreach (var x in Specs) x.RefreshLabel();

        UsedSlots = info.Memory.Modules.Count;
        SlotCount = info.Memory.SlotCount ?? Math.Max(UsedSlots, 1);

        // Platform technologies
        var f = b.Firmware;
        Technologies.Clear();
        AddTech("UEFI", f?.Uefi);
        AddTech("Secure Boot", f?.SecureBoot);
        AddTech("TPM", f?.TpmVersion is null ? (f is null ? null : false) : true, f?.TpmVersion is { } v ? "TPM " + v : null);
        AddTech(Loc.T("tech_virt"), f?.Virtualization, f?.HypervisorRunning == true ? Loc.T("tech_hyperv") : null);

        ExpansionSlots.Clear();
        foreach (var slot in b.Slots ?? Array.Empty<SlotInfo>())
        {
            var row = new ValueRow(slot.Name, slot.Name)
            {
                Value = slot.InUse switch { true => Loc.T("slot_in_use"), false => Loc.T("slot_free"), _ => Fmt.None },
                Level = slot.InUse == true ? Level.Good : Level.Unknown,
            };
            ExpansionSlots.Add(row);
        }
        HasSlots = ExpansionSlots.Count > 0;

        Ports.Clear();
        foreach (var p in b.StoragePorts ?? Array.Empty<string>()) Ports.Add(new ValueRow(p, p));
        HasPorts = Ports.Count > 0;
    }

    private void AddTech(string name, bool? on, string? detail = null)
        => Technologies.Add(new ValueRow(name, name)
        {
            Value = on switch { true => Loc.T("tech_on"), false => Loc.T("tech_off"), _ => Fmt.NoData },
            Level = on switch { true => Level.Good, false => Level.Warning, _ => Level.Unknown },
            Detail = detail,
        });

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var s = snap.Board;
        var st = AppSettings.Current;
        Spec("sp_superio", s.SuperIoName);
        Rows.Sync(Temperatures, s.Temperatures, x => x.Name, x => BoardCardViewModel.Translate(x.Name),
            (r, x) => { r.Value = Fmt.Temp(x.Value); r.Level = Levels.FromTemp(x.Value, st.BoardTempWarn, st.BoardTempHot); });
        Rows.Sync(Fans, s.Fans.Concat(s.Pumps), x => x.Name, x => BoardCardViewModel.Translate(x.Name),
            (r, x) => { r.Value = Fmt.Rpm(x.Value); r.Level = Level.Good; });
        Rows.Sync(Voltages, s.Voltages ?? Array.Empty<NamedValue>(), x => x.Name, x => x.Name,
            (r, x) => { r.Value = Fmt.Volt(x.Value); r.Level = Level.Unknown; });
        HasTemps = Temperatures.Count > 0;
        HasFans = Fans.Count > 0;
        HasVolts = Voltages.Count > 0;

        if (snap.UsbDevices is { } usb)
        {
            // Devices with the same name (e.g. two "USB Input Device") get separate rows
            var named = usb.Select((n, i) => (Key: n + "#" + usb.Take(i).Count(x => x == n), Name: n)).ToList();
            Rows.Sync(UsbDevices, named, x => x.Key, x => x.Name, (r, _) => { r.Value = ""; r.Level = Level.Unknown; });
            UsbUsed = usb.Count;
            OnPropertyChanged(nameof(UsbTitle));
        }
    }

    private void Spec(string key, string? value, string? tooltip = null)
        => Specs.FirstOrDefault(x => x.LabelKey == key)?.Update(value, tooltip);
}

// ═════════════════════════════════════════════════════════════════════════════
//  COOLING AND FANS
// ═════════════════════════════════════════════════════════════════════════════

public sealed class FanDetailViewModel : ObservableObject
{
    private readonly History _history = new(60);
    private string _rpmText = Fmt.None;
    private string _dutyText = "";
    private double _duty;
    private bool _hasDuty;
    private double[] _rpmHistory = Array.Empty<double>();

    public FanDetailViewModel(string key, string name, string source, string sourceKind)
    {
        Key = key;
        Name = name;
        Source = source;
        SourceKind = sourceKind;
    }

    public string Key { get; }
    public string Name { get; }
    public string Source { get; }
    /// <summary>"board", "pump", "gpu", "cooler": for icon and color.</summary>
    public string SourceKind { get; }
    public string RpmText { get => _rpmText; private set => Set(ref _rpmText, value); }
    public string DutyText { get => _dutyText; private set => Set(ref _dutyText, value); }
    public double Duty { get => _duty; private set => Set(ref _duty, value); }
    public bool HasDuty { get => _hasDuty; private set => Set(ref _hasDuty, value); }
    public double[] RpmHistory { get => _rpmHistory; private set => Set(ref _rpmHistory, value); }

    public void Apply(double rpm, double? duty)
    {
        _history.Add(rpm);
        RpmHistory = _history.ToArray();
        RpmText = Fmt.Rpm(rpm);
        HasDuty = duty is not null;
        Duty = duty ?? 0;
        DutyText = duty is null ? "" : Fmt.Percent(duty);
    }
}

public sealed class CoolingViewModel : DetailViewModelBase
{
    private string _cpuTemp = Fmt.None, _gpuTemp = Fmt.None, _boardTemp = Fmt.None, _fanCount = "0";
    private Level _cpuLevel, _gpuLevel, _boardLevel;
    private string _coolerTitle = Loc.T("detecting");
    private string _coolerDetail = "";
    private bool _hasFans;

    public CoolingViewModel(HardwareMonitorService service, SynchronizationContext ui) : base(service, ui) { }

    public string CpuTemp { get => _cpuTemp; private set => Set(ref _cpuTemp, value); }
    public Level CpuLevel { get => _cpuLevel; private set => Set(ref _cpuLevel, value); }
    public string GpuTemp { get => _gpuTemp; private set => Set(ref _gpuTemp, value); }
    public Level GpuLevel { get => _gpuLevel; private set => Set(ref _gpuLevel, value); }
    public string BoardTemp { get => _boardTemp; private set => Set(ref _boardTemp, value); }
    public Level BoardLevel { get => _boardLevel; private set => Set(ref _boardLevel, value); }
    public string FanCount { get => _fanCount; private set => Set(ref _fanCount, value); }
    public string CoolerTitle { get => _coolerTitle; private set => Set(ref _coolerTitle, value); }
    public string CoolerDetail { get => _coolerDetail; private set => Set(ref _coolerDetail, value); }
    public bool HasFans { get => _hasFans; private set => Set(ref _hasFans, value); }

    public ObservableCollection<FanDetailViewModel> Fans { get; } = new();
    public ObservableCollection<ValueRow> Temperatures { get; } = new();

    protected override void OnStatic(StaticSystemInfo info) { }

    protected override void OnLanguageChanged() => Fans.Clear();

    protected override void OnSnapshot(SensorSnapshot snap)
    {
        var st = AppSettings.Current;
        var cpu = snap.Cpu?.Temperature;
        var gpuSensors = snap.Gpus.FirstOrDefault();
        CpuTemp = cpu is null ? Fmt.NoData : Fmt.Temp(cpu);
        CpuLevel = Levels.FromTemp(cpu, st.CpuTempWarn, st.CpuTempHot);
        GpuTemp = gpuSensors?.Temperature is double g ? Fmt.Temp(g) : Fmt.NoData;
        GpuLevel = Levels.FromTemp(gpuSensors?.Temperature, st.GpuTempWarn, st.GpuTempHot);
        var boardMax = snap.Board.Temperatures.Select(t => (double?)t.Value).DefaultIfEmpty().Max();
        BoardTemp = boardMax is null ? Fmt.NoData : Fmt.Temp(boardMax);
        BoardLevel = Levels.FromTemp(boardMax, st.BoardTempWarn, st.BoardTempHot);

        var cooler = CoolerDetector.Detect(snap.Coolers, Static?.CoolerUsbDevices ?? Array.Empty<string>(), snap.Board);
        CoolerTitle = cooler.Title;
        CoolerDetail = cooler.Detail;

        // All fans: motherboard, pump, graphics card, USB cooler. Only those actually reported.
        var list = new List<(string Key, string Name, string Source, string Kind, double Rpm, double? Duty)>();
        var controls = snap.Board.Controls ?? Array.Empty<NamedValue>();
        foreach (var f in snap.Board.Fans)
            list.Add(("b|" + f.Name, BoardCardViewModel.Translate(f.Name), Loc.T("src_board"), "board", f.Value, controls.FirstOrDefault(c => c.Name == f.Name)?.Value));
        foreach (var p in snap.Board.Pumps)
            list.Add(("p|" + p.Name, BoardCardViewModel.Translate(p.Name), Loc.T("src_board"), "pump", p.Value, controls.FirstOrDefault(c => c.Name == p.Name)?.Value));
        if (gpuSensors?.Fans is { } gf)
            foreach (var f in gf)
                list.Add(("g|" + f.Name, f.Name.Replace("GPU ", ""), gpuSensors.Name, "gpu", f.Value, gpuSensors.FanPercent));
        foreach (var c in snap.Coolers)
        {
            foreach (var f in c.Fans) list.Add(("c|" + c.Name + f.Name, f.Name, c.Name, "cooler", f.Value, null));
            foreach (var p in c.Pumps) list.Add(("c|" + c.Name + p.Name, p.Name, c.Name, "pump", p.Value, null));
        }

        var keys = list.Select(x => x.Key).ToHashSet();
        for (int i = Fans.Count - 1; i >= 0; i--) if (!keys.Contains(Fans[i].Key)) Fans.RemoveAt(i);
        foreach (var x in list)
        {
            var vm = Fans.FirstOrDefault(f => f.Key == x.Key);
            if (vm is null) Fans.Add(vm = new FanDetailViewModel(x.Key, x.Name, x.Source, x.Kind));
            vm.Apply(x.Rpm, x.Duty);
        }
        HasFans = Fans.Count > 0;
        FanCount = Fans.Count.ToString();

        // Temperatures
        var temps = new List<(string Key, string Name, double Value, double Warn, double Hot)>();
        if (cpu is double c1) temps.Add(("cpu", Loc.T("nav_cpu"), c1, st.CpuTempWarn, st.CpuTempHot));
        if (gpuSensors?.Temperature is double g1) temps.Add(("gpu", Loc.T("nav_gpu"), g1, st.GpuTempWarn, st.GpuTempHot));
        if (gpuSensors?.HotSpot is double h1) temps.Add(("gpuhs", Loc.T("gpu_hotspot"), h1, st.GpuTempWarn + 10, st.GpuTempHot + 10));
        foreach (var t in snap.Board.Temperatures) temps.Add(("b|" + t.Name, BoardCardViewModel.Translate(t.Name), t.Value, st.BoardTempWarn, st.BoardTempHot));
        foreach (var cl in snap.Coolers) if (cl.LiquidTemp is double lt) temps.Add(("liq|" + cl.Name, Loc.T("liquid_temp"), lt, 40, 50));
        Rows.Sync(Temperatures, temps, x => x.Key, x => x.Name, (r, x) => { r.Value = Fmt.Temp(x.Value); r.Level = Levels.FromTemp(x.Value, x.Warn, x.Hot); });
    }
}
