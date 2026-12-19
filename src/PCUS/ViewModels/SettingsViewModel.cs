using Pcus.Core;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>App operations that depend on WPF/Windows (provided by App).</summary>
public sealed class AppActions
{
    public required Action<string> CopyText { get; init; }
    public required Func<Task<bool>> InstallDriverAsync { get; init; }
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
    }

    private static AppSettings S => AppSettings.Current;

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
    public bool DriverInstalled => PawnIo.IsInstalled();
    public string DriverStatusText => _driverMessageKey is not null
        ? Loc.T(_driverMessageKey)
        : Loc.T(DriverInstalled ? "set_driver_ok" : "set_driver_missing");
    public bool DriverBusy => _driverBusy;

    private async Task InstallDriverAsync()
    {
        _driverBusy = true;
        _driverMessageKey = "pawnio_installing";
        RaiseDriver();
        bool ok = false;
        try { ok = await _actions.InstallDriverAsync(); }
        catch (Exception ex) { Log.Error("Driver install failed", ex); }
        _driverBusy = false;
        _driverMessageKey = ok ? "pawnio_done" : "pawnio_failed";
        RaiseDriver();
    }

    private void RaiseDriver()
    {
        OnPropertyChanged(nameof(DriverInstalled));
        OnPropertyChanged(nameof(DriverStatusText));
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

    public string AppRamText { get => _appRam; private set => Set(ref _appRam, value); }
    public string AppCpuText { get => _appCpu; private set => Set(ref _appCpu, value); }

    /// <summary>Called once per second: PCUS's memory and CPU usage.</summary>
    public void UpdateResources()
    {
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
        if (_autoStartError is not null) AutoStartError = Loc.T("set_autostart_fail");
    }
}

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
