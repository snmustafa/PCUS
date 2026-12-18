using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.ViewModels;

/// <summary>Small indicator for a temperature or fan sensor.</summary>
public sealed class SensorChipViewModel : ObservableObject
{
    private string _valueText = Fmt.None;
    private Level _level = Level.Unknown;

    public SensorChipViewModel(string key, string name)
    {
        Key = key;
        Name = name;
    }

    public string Key { get; }
    public string Name { get; }
    public string ValueText { get => _valueText; set => Set(ref _valueText, value); }
    public Level Level { get => _level; set => Set(ref _level, value); }
}

public sealed class BoardCardViewModel : ObservableObject
{
    private string _vendor = "";
    private string _model = Loc.T("board_detecting");
    private string _chipset = Fmt.None;
    private string _chipsetSource = "";
    private string _bios = Fmt.None;
    private string _biosDate = Fmt.None;
    private string _biosVendor = "";
    private string _socket = Fmt.None;
    private string _ramType = Fmt.None;
    private string _slotsText = Fmt.None;
    private int _slotCount = 4;
    private int _usedSlots;
    private string _superIo = "";
    private bool _hasTemps;
    private int _usbPorts;
    private int _usbUsed;
    private string _usbText = "";
    private string? _usbTooltip;
    private bool _hasFans;

    public string Vendor { get => _vendor; private set => Set(ref _vendor, value); }
    public string Model { get => _model; private set => Set(ref _model, value); }
    public string Chipset { get => _chipset; private set => Set(ref _chipset, value); }
    public string ChipsetSource { get => _chipsetSource; private set => Set(ref _chipsetSource, value); }
    public string ChipsetBadge => _chipset == Fmt.NoData || _chipset == Fmt.None ? Loc.T("chipset_unknown") : Loc.F("chipset_badge", _chipset);
    public string? ChipsetTooltip => string.IsNullOrEmpty(_chipsetSource) ? null : Loc.F("source_fmt", _chipsetSource);
    public string Bios { get => _bios; private set => Set(ref _bios, value); }
    public string BiosDate { get => _biosDate; private set => Set(ref _biosDate, value); }
    public string BiosVendor { get => _biosVendor; private set => Set(ref _biosVendor, value); }
    public string Socket { get => _socket; private set => Set(ref _socket, value); }
    public string RamType { get => _ramType; private set => Set(ref _ramType, value); }
    public string SlotsText { get => _slotsText; private set => Set(ref _slotsText, value); }
    public int SlotCount { get => _slotCount; private set => Set(ref _slotCount, value); }
    public int UsedSlots { get => _usedSlots; private set => Set(ref _usedSlots, value); }
    public string SuperIo { get => _superIo; private set => Set(ref _superIo, value); }
    public bool HasTemps { get => _hasTemps; private set => Set(ref _hasTemps, value); }
    public int UsbPorts { get => _usbPorts; private set => Set(ref _usbPorts, value); }
    public int UsbUsed { get => _usbUsed; private set => Set(ref _usbUsed, value); }
    public string UsbText { get => _usbText; private set => Set(ref _usbText, value); }
    public string? UsbTooltip { get => _usbTooltip; private set => Set(ref _usbTooltip, value); }

    /// <summary>Connected USB devices (highlighted on the motherboard diagram).</summary>
    public void ApplyUsb(IReadOnlyList<string>? devices)
    {
        if (devices is null) return;
        UsbUsed = devices.Count;
        UsbText = Loc.F("usb_connected", devices.Count);
        UsbTooltip = devices.Count == 0 ? null : Loc.T("usb_tip") + "\n\n" + string.Join("\n", devices.Select(d => "• " + d));
    }
    public bool HasFans { get => _hasFans; private set => Set(ref _hasFans, value); }

    public ObservableCollection<SensorChipViewModel> Temperatures { get; } = new();
    public ObservableCollection<SensorChipViewModel> Fans { get; } = new();

    public void Apply(StaticSystemInfo info)
    {
        // The language may have changed: re-translate sensor names
        Temperatures.Clear();
        Fans.Clear();
        var b = info.Board;
        Vendor = b.Manufacturer ?? "";
        Model = b.Product ?? Loc.T("model_na");
        Chipset = b.Chipset ?? Fmt.NoData;
        ChipsetSource = b.ChipsetSource switch { "driver" => Loc.T("src_driver"), "model" => Loc.T("src_model"), _ => "" };
        OnPropertyChanged(nameof(ChipsetBadge));
        OnPropertyChanged(nameof(ChipsetTooltip));
        Bios = b.BiosVersion ?? Fmt.NoData;
        BiosDate = b.BiosDate?.ToString("dd.MM.yyyy") ?? Fmt.NoData;
        BiosVendor = b.BiosVendor ?? "";
        Socket = info.Cpu.Socket ?? Fmt.NoData;
        UsbPorts = b.UsbPortCount ?? 0;

        // Supported memory type: the type of the installed modules is the type the motherboard supports
        RamType = info.Memory.Type is { } t ? t : Fmt.NoData;

        UsedSlots = info.Memory.Modules.Count;
        if (info.Memory.SlotCount is int slots)
        {
            SlotCount = slots;
            SlotsText = Loc.F("slots_used", UsedSlots, slots);
        }
        else
        {
            SlotCount = Math.Max(UsedSlots, 1);
            SlotsText = Loc.F("slots_used_nototal", UsedSlots);
        }
    }

    public void Apply(BoardSensors s)
    {
        SuperIo = s.SuperIoName is null ? "" : Loc.F("superio_fmt", s.SuperIoName);
        var st = AppSettings.Current;

        Sync(Temperatures, s.Temperatures, v => Fmt.Temp(v), v => Levels.FromTemp(v, st.BoardTempWarn, st.BoardTempHot));
        Sync(Fans, s.Fans.Concat(s.Pumps).ToList(), v => Fmt.Rpm(v), _ => Level.Good);
        HasTemps = Temperatures.Count > 0;
        HasFans = Fans.Count > 0;
    }

    /// <summary>Updates the collection in place (recreating it every second causes flicker).</summary>
    private static void Sync(ObservableCollection<SensorChipViewModel> target, IReadOnlyList<NamedValue> source,
                             Func<double, string> format, Func<double, Level> level)
    {
        var keys = new HashSet<string>(source.Select(x => x.Name));
        for (int i = target.Count - 1; i >= 0; i--)
            if (!keys.Contains(target[i].Key)) target.RemoveAt(i);

        foreach (var item in source)
        {
            var chip = target.FirstOrDefault(c => c.Key == item.Name);
            if (chip is null)
            {
                chip = new SensorChipViewModel(item.Name, Translate(item.Name));
                target.Add(chip);
            }
            chip.ValueText = format(item.Value);
            chip.Level = level(item.Value);
        }
    }

    /// <summary>Translates LibreHardwareMonitor's English sensor names into Turkish.</summary>
    internal static string Translate(string name)
    {
        var s = name;
        if (!Loc.IsTurkish) return s.Replace(" #", " ");
        s = Regex.Replace(s, @"\bCPU\b", "İşlemci");
        s = Regex.Replace(s, @"\bSystem\b", "Sistem");
        s = Regex.Replace(s, @"\bChassis\b", "Kasa");
        s = Regex.Replace(s, @"\bMotherboard\b", "Anakart");
        s = Regex.Replace(s, @"\bChipset\b", "Yonga seti");
        s = Regex.Replace(s, @"\bTemperature\b", "Sıcaklık");
        s = Regex.Replace(s, @"\bPump\b", "Pompa");
        s = Regex.Replace(s, @"\bFan\b", "Fan");
        s = Regex.Replace(s, @"\bCore\b", "Çekirdek");
        s = s.Replace(" #", " ");
        return s;
    }
}
