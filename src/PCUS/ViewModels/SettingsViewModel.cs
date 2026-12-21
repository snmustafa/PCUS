using Pcus.Core;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>App operations that depend on WPF/Windows (provided by App).</summary>
public sealed class AppActions
{
    public required Action<string> CopyText { get; init; }
    public required Func<Task<PawnIoRepairResult>> RepairDriverAsync { get; init; }
    public required Action ApplyOverlay { get; init; }
    /// <summary>Called after settings were restored from a cloud backup (language, overlay… are re-applied).</summary>
    public required Action SettingsRestored { get; init; }
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppActions _actions;
    private bool _startWithWindows;
    private string? _autoStartError;
    private bool _driverBusy;
    private string? _driverMessageKey;

    public SettingsViewModel(AppActions actions)
    {
        _actions = actions;
        _startWithWindows = AppSettings.Current.StartWithWindows;
        AdjustCommand = new RelayCommand(p => Adjust(p as string));
        SetRefreshCommand = new RelayCommand(p => { if (int.TryParse(p as string, out var ms)) RefreshMs = ms; });
        SetLanguageCommand = new RelayCommand(p => { if (p is string lang) Language = lang; });
        InstallDriverCommand = new RelayCommand(async _ => await InstallDriverAsync(), _ => !_driverBusy);
        OpenLogsCommand = new RelayCommand(_ => Shell.OpenFolder(Log.Folder));
        Loc.Changed += RaiseAll;
        RefreshDriverState();
    }

    private static AppSettings S => AppSettings.Current;

    /// <summary>Account section (sign in with Google / GitHub, settings backup).</summary>
    public AccountViewModel? Account { get; set; }

    /// <summary>Re-reads every setting (after a restore from backup).</summary>
    public void ReloadAll()
    {
        _startWithWindows = S.StartWithWindows;
        OnPropertyChanged(string.Empty);
    }

    public RelayCommand AdjustCommand { get; }
    public RelayCommand SetRefreshCommand { get; }
    public RelayCommand SetLanguageCommand { get; }
    public RelayCommand InstallDriverCommand { get; }
    public RelayCommand OpenLogsCommand { get; }

    // ── Language ──
    public string Language
    {
        get => S.Language;
        set
        {
            if (S.Language == value) return;
            S.Language = value;
            S.Save();
            Loc.Instance.SetLanguage(value); // the whole UI switches to the new language instantly
        }
    }

    public bool IsTurkish => S.Language == "tr";
    public bool IsEnglish => S.Language == "en";

    // ── Start with Windows ──
    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (_startWithWindows == value) return;
            var ok = value ? AutoStart.Enable() : AutoStart.Disable();
            if (ok)
            {
                _startWithWindows = value;
                S.StartWithWindows = value;
                S.Save();
                AutoStartError = null;
            }
            else
            {
                AutoStartError = Loc.T("set_autostart_fail");
            }
            OnPropertyChanged();
        }
    }

    public string? AutoStartError
    {
        get => _autoStartError;
        private set { if (Set(ref _autoStartError, value)) OnPropertyChanged(nameof(HasAutoStartError)); }
    }

    public bool HasAutoStartError => !string.IsNullOrEmpty(_autoStartError);

    /// <summary>Sync the page when changed from the tray menu.</summary>
    public void RefreshAutoStart()
    {
        _startWithWindows = S.StartWithWindows;
        OnPropertyChanged(nameof(StartWithWindows));
    }

    public bool CloseToTray
    {
        get => S.CloseToTray;
        set { S.CloseToTray = value; S.Save(); OnPropertyChanged(); }
    }

    public bool Notifications
    {
        get => S.Notifications;
        set { S.Notifications = value; S.Save(); OnPropertyChanged(); }
    }

    // ── Live usage overlay ──
    public bool OverlayEnabled { get => S.OverlayEnabled; set { S.OverlayEnabled = value; SaveOverlay(); } }
    public bool OverlayCpuTemp { get => S.OverlayCpuTemp; set { S.OverlayCpuTemp = value; SaveOverlay(); } }
    public bool OverlayCpuLoad { get => S.OverlayCpuLoad; set { S.OverlayCpuLoad = value; SaveOverlay(); } }
    public bool OverlayGpuTemp { get => S.OverlayGpuTemp; set { S.OverlayGpuTemp = value; SaveOverlay(); } }
    public bool OverlayGpuLoad { get => S.OverlayGpuLoad; set { S.OverlayGpuLoad = value; SaveOverlay(); } }
    public bool OverlayRam { get => S.OverlayRam; set { S.OverlayRam = value; SaveOverlay(); } }

    public IReadOnlyList<OptionItem> OverlayPositions => new[]
    {
        new OptionItem("TopLeft", Loc.T("ov_pos_tl"), S.OverlayPosition == "TopLeft"),
        new OptionItem("TopRight", Loc.T("ov_pos_tr"), S.OverlayPosition == "TopRight"),
        new OptionItem("BottomLeft", Loc.T("ov_pos_bl"), S.OverlayPosition == "BottomLeft"),
        new OptionItem("BottomRight", Loc.T("ov_pos_br"), S.OverlayPosition == "BottomRight"),
    };

    public IReadOnlyList<OptionItem> OverlayOpacities => new[] { 35, 55, 75, 90 }
        .Select(v => new OptionItem(v.ToString(System.Globalization.CultureInfo.InvariantCulture), Fmt.Percent(v), S.OverlayOpacity == v))
        .ToList();

    public IReadOnlyList<OptionItem> OverlaySizes => new[]
    {
        new OptionItem("11", Loc.T("ov_size_s"), S.OverlayFontSize == 11),
        new OptionItem("12", Loc.T("ov_size_m"), S.OverlayFontSize == 12),
        new OptionItem("14", Loc.T("ov_size_l"), S.OverlayFontSize == 14),
    };

    public string OverlayPreview => Views.OverlayText.Preview(S);

    public RelayCommand SetOverlayPositionCommand => _setOverlayPosition ??= new RelayCommand(p => { if (p is string v) { S.OverlayPosition = v; SaveOverlay(); } });
    public RelayCommand SetOverlayOpacityCommand => _setOverlayOpacity ??= new RelayCommand(p => { if (int.TryParse(p as string, out var v)) { S.OverlayOpacity = v; SaveOverlay(); } });
    public RelayCommand SetOverlaySizeCommand => _setOverlaySize ??= new RelayCommand(p => { if (int.TryParse(p as string, out var v)) { S.OverlayFontSize = v; SaveOverlay(); } });
    private RelayCommand? _setOverlayPosition, _setOverlayOpacity, _setOverlaySize;

    private void SaveOverlay()
    {
        S.Save();
        _actions.ApplyOverlay();
        RefreshOverlay();
    }

    /// <summary>Re-reads all overlay settings (also called when toggled from the tray menu).</summary>
    public void RefreshOverlay()
    {
        foreach (var name in new[] { nameof(OverlayEnabled), nameof(OverlayCpuTemp), nameof(OverlayCpuLoad), nameof(OverlayGpuTemp),
                                     nameof(OverlayGpuLoad), nameof(OverlayRam), nameof(OverlayPositions), nameof(OverlayOpacities),
                                     nameof(OverlaySizes), nameof(OverlayPreview) })
            OnPropertyChanged(name);
    }

    // ── Refresh rate ──
    public int RefreshMs
    {
        get => S.RefreshMs;
        set
        {
            S.RefreshMs = Math.Clamp(value, 500, 10000);
            S.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(RefreshOptions));
        }
    }

    public IReadOnlyList<RefreshOption> RefreshOptions => new[] { 500, 1000, 2000, 5000 }
        .Select(ms => new RefreshOption(ms, Loc.F("set_seconds", (ms / 1000.0).ToString("0.#", Loc.Culture)), ms == S.RefreshMs))
        .ToList();

    // ── Temperature limits ──
    public string CpuWarn => Fmt.Temp(S.CpuTempWarn);
    public string CpuHot => Fmt.Temp(S.CpuTempHot);
    public string GpuWarn => Fmt.Temp(S.GpuTempWarn);
    public string GpuHot => Fmt.Temp(S.GpuTempHot);

    /// <summary>Parameter like "CpuWarn:+5". The warm threshold always stays below the hot threshold.</summary>
    private void Adjust(string? arg)
    {
        if (arg is null) return;
        var parts = arg.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var delta)) return;

        switch (parts[0])
        {
            case "CpuWarn": S.CpuTempWarn = Math.Clamp(S.CpuTempWarn + delta, 40, S.CpuTempHot - 5); break;
            case "CpuHot": S.CpuTempHot = Math.Clamp(S.CpuTempHot + delta, S.CpuTempWarn + 5, 110); break;
            case "GpuWarn": S.GpuTempWarn = Math.Clamp(S.GpuTempWarn + delta, 40, S.GpuTempHot - 5); break;
            case "GpuHot": S.GpuTempHot = Math.Clamp(S.GpuTempHot + delta, S.GpuTempWarn + 5, 110); break;
            default: return;
        }
        S.Save();
        OnPropertyChanged(nameof(CpuWarn));
        OnPropertyChanged(nameof(CpuHot));
        OnPropertyChanged(nameof(GpuWarn));
        OnPropertyChanged(nameof(GpuHot));
    }

    // ── Sensor driver (PawnIO) ──
    private PawnIoState? _driverState;

    public string DriverStatusText
    {
        get
        {
            if (_driverMessageKey is not null) return Loc.T(_driverMessageKey);
            var st = _driverState;
            if (st is null) return Loc.T("detecting");
            var text = Loc.T(st.StatusKey);
            return st.Version is { } v && v > new Version(0, 0) ? $"{text} · v{v}" : text;
        }
    }

    public Level DriverLevel => _driverState is null ? Level.Unknown : _driverState.Healthy ? Level.Good : Level.Warning;
    public bool DriverBusy => _driverBusy;

    /// <summary>Re-reads the driver state (cheap: registry + service query + one device open).</summary>
    public void RefreshDriverState()
    {
        Task.Run(() =>
        {
            try { return PawnIo.GetState(); }
            catch (Exception ex) { Log.Warn("PawnIO state check failed: " + ex.Message); return null; }
        }).ContinueWith(t =>
        {
            _driverState = t.Result;
            RaiseDriver();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async Task InstallDriverAsync()
    {
        _driverBusy = true;
        _driverMessageKey = "pawnio_installing";
        RaiseDriver();
        var result = PawnIoRepairResult.Failed;
        try { result = await _actions.RepairDriverAsync(); }
        catch (Exception ex) { Log.Error("Driver repair failed", ex); }
        _driverBusy = false;
        _driverMessageKey = result switch
        {
            PawnIoRepairResult.Ok => "pawnio_done",
            PawnIoRepairResult.RebootRequired => "pawnio_reboot",
            PawnIoRepairResult.NotEmbedded => "pawnio_not_embedded",
            _ => "pawnio_failed",
        };
        RaiseDriver();
        RefreshDriverState();
    }

    private void RaiseDriver()
    {
        OnPropertyChanged(nameof(DriverStatusText));
        OnPropertyChanged(nameof(DriverLevel));
        OnPropertyChanged(nameof(DriverBusy));
        InstallDriverCommand.RaiseCanExecuteChanged();
    }

    public string VersionText => Loc.F("set_version", AppInfo.Version);

    // ── PCUS's own resource usage ──
    private readonly System.Diagnostics.Process _self = System.Diagnostics.Process.GetCurrentProcess();
    private TimeSpan _lastCpu;
    private DateTime _lastSample = DateTime.MinValue;
    private string _appRam = Fmt.None;
    private string _appCpu = Fmt.None;
    private int _resourceTicks;

    public string AppRamText { get => _appRam; private set => Set(ref _appRam, value); }
    public string AppCpuText { get => _appCpu; private set => Set(ref _appCpu, value); }

    /// <summary>Called once per second: PCUS's memory and CPU usage.</summary>
    public void UpdateResources()
    {
        if (++_resourceTicks % 15 == 0 && !_driverBusy) RefreshDriverState();
        try
        {
            _self.Refresh();
            AppRamText = string.Format(Loc.Culture, "{0:0} MB", _self.WorkingSet64 / (1024d * 1024));
            var now = DateTime.UtcNow;
            var cpu = _self.TotalProcessorTime;
            if (_lastSample != DateTime.MinValue)
            {
                var pct = (cpu - _lastCpu).TotalMilliseconds / (now - _lastSample).TotalMilliseconds / Environment.ProcessorCount * 100;
                AppCpuText = string.Format(Loc.Culture, Loc.IsTurkish ? "%{0:0.0}" : "{0:0.0}%", Math.Max(0, pct));
            }
            _lastCpu = cpu;
            _lastSample = now;
        }
        catch { /* process info unavailable */ }
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(IsTurkish));
        OnPropertyChanged(nameof(IsEnglish));
        OnPropertyChanged(nameof(RefreshOptions));
        OnPropertyChanged(nameof(CpuWarn));
        OnPropertyChanged(nameof(CpuHot));
        OnPropertyChanged(nameof(GpuWarn));
        OnPropertyChanged(nameof(GpuHot));
        OnPropertyChanged(nameof(DriverStatusText));
        OnPropertyChanged(nameof(VersionText));
        RefreshOverlay();
        if (_autoStartError is not null) AutoStartError = Loc.T("set_autostart_fail");
    }
}

/// <summary>A choice in a segmented control (Value is passed as the command parameter).</summary>
public sealed record OptionItem(string Value, string Label, bool IsSelected);

public sealed record RefreshOption(int Ms, string Label, bool IsSelected)
{
    public string Param => Ms.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Shared links for the About and project sections.</summary>
public sealed class InfoViewModel : ObservableObject
{
    public const string Email = "mustafagehan01@gmail.com";
    public const string GitHub = "https://github.com/snmustafa";
    public const string Instagram = "https://instagram.com/snmustafa01";
    public const string BuyMeACoffee = "https://buymeacoffee.com/snmustafa";

    private readonly AppActions _actions;
    private bool _copied;
    private CancellationTokenSource? _copiedReset;

    public InfoViewModel(AppActions actions)
    {
        _actions = actions;
        OpenGitHubCommand = new RelayCommand(_ => Shell.OpenUrl(GitHub));
        OpenInstagramCommand = new RelayCommand(_ => Shell.OpenUrl(Instagram));
        OpenCoffeeCommand = new RelayCommand(_ => Shell.OpenUrl(BuyMeACoffee));
        SendMailCommand = new RelayCommand(_ => Shell.OpenUrl("mailto:" + Email + "?subject=" + Uri.EscapeDataString(Loc.T("mail_subject"))));
        CopyEmailCommand = new RelayCommand(_ => CopyEmail());
        Loc.Changed += () => OnPropertyChanged(nameof(VersionText));
    }

    public string EmailText => Email;
    public string GitHubText => "github.com/snmustafa";
    public string InstagramText => "@snmustafa01";
    public string CoffeeText => "buymeacoffee.com/snmustafa";
    public string VersionText => Loc.F("set_version", AppInfo.Version);

    public RelayCommand OpenGitHubCommand { get; }
    public RelayCommand OpenInstagramCommand { get; }
    public RelayCommand OpenCoffeeCommand { get; }
    public RelayCommand SendMailCommand { get; }
    public RelayCommand CopyEmailCommand { get; }

    /// <summary>"Copied" feedback (visible for 2 seconds).</summary>
    public bool Copied { get => _copied; private set => Set(ref _copied, value); }

    private async void CopyEmail()
    {
        try
        {
            _actions.CopyText(Email);
            Copied = true;
            _copiedReset?.Cancel();
            _copiedReset = new CancellationTokenSource();
            await Task.Delay(2000, _copiedReset.Token);
            Copied = false;
        }
        catch (TaskCanceledException) { }
        catch (Exception ex) { Log.Warn("Could not copy email: " + ex.Message); }
    }
}
