using System.Collections.ObjectModel;
using Pcus.Core;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>One driver row on the Drivers page.</summary>
public sealed class DriverItemViewModel : ObservableObject
{
    private readonly DriverEntry _e;

    public DriverItemViewModel(DriverEntry entry)
    {
        _e = entry;
        OpenCommand = new RelayCommand(_ => Shell.OpenUrl(_e.Url));
    }

    public string Device => _e.Device;
    public string Component => Loc.T(_e.ComponentKey);
    public string InstalledText => _e.Installed is null ? Loc.T("drv_not_installed") : _e.Installed;
    public string InstalledDateText => _e.InstalledDate is DateTime d ? d.ToString("d", Loc.Culture) : "";
    public string LatestText => _e.Latest ?? Loc.T("drv_latest_unknown");
    public string LatestDateText => _e.LatestDate is DateTime d ? d.ToString("d", Loc.Culture) : "";
    public bool LatestKnown => _e.Latest is not null;
    public string SourceText => _e.LatestSourceKey is null ? "" : Loc.T(_e.LatestSourceKey);
    public string Note => _e.NoteKey is null ? "" : Loc.T(_e.NoteKey);
    public string Url => _e.Url;

    public string StatusText => Loc.T(_e.State switch
    {
        DriverState.UpToDate => "drv_st_ok",
        DriverState.Outdated => "drv_st_old",
        DriverState.Missing => "drv_st_missing",
        _ => "drv_st_unknown",
    });

    public Level Level => _e.State switch
    {
        DriverState.UpToDate => Level.Good,
        DriverState.Outdated => Level.Warning,
        DriverState.Missing => Level.Critical,
        _ => Level.Unknown,
    };

    public string ButtonText => Loc.T(_e.State is DriverState.Outdated or DriverState.Missing ? "drv_download" : "drv_official");
    public RelayCommand OpenCommand { get; }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed class DriversViewModel : ObservableObject
{
    private bool _checking;
    private bool _checkedOnce;
    private DriverReport? _report;
    private CancellationTokenSource? _cts;

    public DriversViewModel()
    {
        CheckCommand = new RelayCommand(_ => _ = CheckAsync(), _ => !_checking);
        Loc.Changed += () =>
        {
            foreach (var i in GpuItems.Concat(CpuItems)) i.Refresh();
            RaiseSummary();
        };
    }

    public ObservableCollection<DriverItemViewModel> GpuItems { get; } = new();
    public ObservableCollection<DriverItemViewModel> CpuItems { get; } = new();
    public RelayCommand CheckCommand { get; }

    public bool IsChecking { get => _checking; private set { if (Set(ref _checking, value)) CheckCommand.RaiseCanExecuteChanged(); } }
    public bool HasGpu => GpuItems.Count > 0;
    public bool HasCpu => CpuItems.Count > 0;
    public bool ShowEmptyGpu => _report is not null && GpuItems.Count == 0;

    public string LastCheckText => _checking ? Loc.T("drv_checking")
        : _report is null ? Loc.T("drv_not_checked")
        : Loc.F("drv_last_check", _report.CheckedAt.ToString("t", Loc.Culture));

    public string ListInfoText => _report?.ListDate is string d
        ? Loc.F(_report.Online ? "drv_list_online" : "drv_list_offline", d)
        : "";

    public string SummaryText
    {
        get
        {
            if (_report is null) return "";
            int old = _report.Entries.Count(e => e.State == DriverState.Outdated);
            int missing = _report.Entries.Count(e => e.State == DriverState.Missing);
            if (old == 0 && missing == 0)
                return _report.Entries.Any(e => e.State == DriverState.UpToDate) ? Loc.T("drv_sum_ok") : Loc.T("drv_sum_unknown");
            return Loc.F("drv_sum_issues", old, missing);
        }
    }

    public Level SummaryLevel => _report is null ? Level.Unknown
        : _report.Entries.Any(e => e.State == DriverState.Missing) ? Level.Critical
        : _report.Entries.Any(e => e.State == DriverState.Outdated) ? Level.Warning
        : _report.Entries.Any(e => e.State == DriverState.UpToDate) ? Level.Good
        : Level.Unknown;

    /// <summary>The check runs the first time the page is opened (not at startup: it needs the network).</summary>
    public void EnsureChecked()
    {
        if (_checkedOnce) return;
        _checkedOnce = true;
        _ = CheckAsync();
    }

    private async Task CheckAsync()
    {
        if (_checking) return;
        IsChecking = true;
        OnPropertyChanged(nameof(LastCheckText));
        _cts?.Cancel();
        _cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            var report = await Task.Run(() => DriverService.CheckAsync(_cts.Token));
            _report = report;
            GpuItems.Clear();
            CpuItems.Clear();
            foreach (var e in report.Entries)
                (e.Group == "gpu" ? GpuItems : CpuItems).Add(new DriverItemViewModel(e));
            foreach (var e in report.Entries)
                Log.Info($"Driver: {e.Device} · {e.ComponentKey} · installed {e.Installed ?? "-"} · latest {e.Latest ?? "-"} · {e.State}");
        }
        catch (Exception ex)
        {
            Log.Error("Driver check failed", ex);
        }
        finally
        {
            IsChecking = false;
            RaiseSummary();
        }
    }

    private void RaiseSummary()
    {
        OnPropertyChanged(nameof(LastCheckText));
        OnPropertyChanged(nameof(ListInfoText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(SummaryLevel));
        OnPropertyChanged(nameof(HasGpu));
        OnPropertyChanged(nameof(HasCpu));
        OnPropertyChanged(nameof(ShowEmptyGpu));
    }
}
