using System.IO;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

public sealed class DashboardViewModel : ObservableObject
{
    private readonly SynchronizationContext _ui;
    private StaticSystemInfo? _static;
    private int _tick;

    private bool _isLoading = true;
    private string _machineText = Environment.MachineName;
    private DateTime? _lastUpdate;

    public DashboardViewModel(HardwareMonitorService service, SynchronizationContext ui)
    {
        _ui = ui;
        OpenCommand = new RelayCommand(p => { if (p is string key) NavigateRequested?.Invoke(key); });
        service.StaticInfoReady += OnStaticInfo;
        service.SnapshotReady += OnSnapshot;
        Loc.Changed += OnLanguageChanged;
    }

    /// <summary>Called when a card is clicked (parameter: menu key, e.g. "nav_cpu").</summary>
    public Action<string>? NavigateRequested { get; set; }
    public RelayCommand OpenCommand { get; }

    public CpuCardViewModel Cpu { get; } = new();
    public GpuCardViewModel Gpu { get; } = new();
    public RamCardViewModel Ram { get; } = new();
    public StorageCardViewModel Storage { get; } = new();
    public BoardCardViewModel Board { get; } = new();

    public bool IsLoading { get => _isLoading; private set { if (Set(ref _isLoading, value)) OnPropertyChanged(nameof(StatusText)); } }
    public string MachineText { get => _machineText; private set => Set(ref _machineText, value); }

    /// <summary>"Last update 09:41:05" or "Detecting hardware…"</summary>
    public string StatusText => IsLoading || _lastUpdate is null
        ? Loc.T("detecting_hw")
        : Loc.F("last_update", _lastUpdate.Value.ToString("HH:mm:ss"));

    // Background thread
    private void OnStaticInfo(StaticSystemInfo info)
    {
        _static = info;
        _ui.Post(_ => ApplyStatic(info), null);
    }

    private void ApplyStatic(StaticSystemInfo info)
    {
        MachineText = info.OsName is null ? info.MachineName : $"{info.MachineName}  ·  {info.OsName}";
        Cpu.Apply(info.Cpu);
        Gpu.Apply(info.Gpus);
        Ram.Apply(info.Memory);
        Storage.Apply(info.Disks);
        Board.Apply(info);
    }

    /// <summary>When the language changes (UI thread): regenerate static texts in the new language.</summary>
    private void OnLanguageChanged()
    {
        if (_static is not null) ApplyStatic(_static);
        OnPropertyChanged(nameof(StatusText));
    }

    // Background thread: heavy work (cooler matching, disk space) happens here; only results go to the UI
    private void OnSnapshot(SensorSnapshot snapshot)
    {
        var usb = _static?.CoolerUsbDevices ?? Array.Empty<string>();
        var cooler = CoolerDetector.Detect(snapshot.Coolers, usb, snapshot.Board);

        // Disk usage doesn't change every second; reading it every 5 refreshes is enough
        IReadOnlyDictionary<char, VolumeUsage>? volumes = null;
        if (_static is not null && _tick++ % 5 == 0)
            volumes = ReadVolumes(_static.Disks.SelectMany(d => d.DriveLetters));

        _ui.Post(_ =>
        {
            try
            {
                Cpu.Apply(snapshot.Cpu, cooler);
                Gpu.Apply(snapshot.Gpus, snapshot.DriverLoaded);
                Ram.Apply(snapshot.Memory);
                Storage.Apply(snapshot.Storage, volumes);
                Board.Apply(snapshot.Board);
                Board.ApplyUsb(snapshot.UsbDevices);
                _lastUpdate = snapshot.Time;
                if (_static is not null) IsLoading = false;
                OnPropertyChanged(nameof(StatusText));
            }
            catch (Exception ex)
            {
                Log.Error("UI update failed", ex);
            }
        }, null);
    }

    private static Dictionary<char, VolumeUsage> ReadVolumes(IEnumerable<char> letters)
    {
        var result = new Dictionary<char, VolumeUsage>();
        foreach (var letter in letters.Distinct())
        {
            try
            {
                var drive = new DriveInfo(letter + @":\");
                if (!drive.IsReady) continue;
                result[letter] = new VolumeUsage(letter, drive.TotalSize, drive.TotalFreeSpace);
            }
            catch
            {
                // Locked (BitLocker) or inaccessible partition: skip
            }
        }
        return result;
    }
}
