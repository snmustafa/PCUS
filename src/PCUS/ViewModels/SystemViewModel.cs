using System.Collections.ObjectModel;
using System.Text;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>
/// System page: operating system, hardware summary (copyable), uptime,
/// plus the About and "Let's build a project" content.
/// </summary>
public sealed class SystemViewModel : DetailViewModelBase
{
    private readonly AppActions _actions;
    private string _uptime = Fmt.None;
    private string _osTitle = "Windows";
    private string _osSubtitle = "";
    private bool _summaryCopied;
    private CancellationTokenSource? _copiedReset;

    public SystemViewModel(HardwareMonitorService service, SynchronizationContext ui, AppActions actions, InfoViewModel info)
        : base(service, ui)
    {
        _actions = actions;
        Info = info;
        CopySummaryCommand = new RelayCommand(_ => CopySummary());
        foreach (var k in new[] { "sp_computer", "sp_os", "sp_os_version", "sp_arch_os", "sp_install_date", "sp_last_boot" })
            OsSpecs.Add(new SpecItem(k));
        foreach (var k in new[] { "nav_cpu", "nav_gpu", "nav_ram", "nav_board", "nav_storage" })
            Hardware.Add(new SpecItem(k));
        UpdateUptime();
    }

    /// <summary>About and project links (GitHub, Instagram, email).</summary>
    public InfoViewModel Info { get; }

    public string Uptime { get => _uptime; private set => Set(ref _uptime, value); }
    public string OsTitle { get => _osTitle; private set => Set(ref _osTitle, value); }
    public string OsSubtitle { get => _osSubtitle; private set => Set(ref _osSubtitle, value); }
    public bool SummaryCopied { get => _summaryCopied; private set => Set(ref _summaryCopied, value); }

    public ObservableCollection<SpecItem> OsSpecs { get; } = new();
    public ObservableCollection<SpecItem> Hardware { get; } = new();
    public RelayCommand CopySummaryCommand { get; }

    protected override void OnStatic(StaticSystemInfo info)
    {
        var os = info.Os;
        OsTitle = os?.Caption?.Replace("Microsoft ", "") ?? info.OsName ?? "Windows";
        OsSubtitle = string.Join("  ·  ", new[] { info.MachineName, os?.DisplayVersion, os?.Architecture }.Where(x => !string.IsNullOrWhiteSpace(x)));

        Spec(OsSpecs, "sp_computer", info.MachineName);
        Spec(OsSpecs, "sp_os", os?.Caption ?? info.OsName);
        Spec(OsSpecs, "sp_os_version", os?.DisplayVersion ?? os?.Version);
        Spec(OsSpecs, "sp_arch_os", os?.Architecture);
        Spec(OsSpecs, "sp_install_date", os?.InstallDate?.ToString("dd.MM.yyyy"));
        Spec(OsSpecs, "sp_last_boot", os?.LastBoot?.ToString("dd.MM.yyyy HH:mm"));

        Spec(Hardware, "nav_cpu", info.Cpu.Name);
        Spec(Hardware, "nav_gpu", string.Join(", ", info.Gpus.Select(g => g.Name).Where(n => n is not null)));
        double ram = info.Memory.Modules.Sum(m => m.CapacityBytes ?? 0);
        Spec(Hardware, "nav_ram", ram > 0 ? $"{Fmt.Bytes(ram)} {info.Memory.Type} {(info.Memory.SpeedMts is int s ? s + " MT/s" : "")}".Trim() : null);
        Spec(Hardware, "nav_board", string.Join(" ", new[] { info.Board.Manufacturer, info.Board.Product }.Where(x => x is not null)));
        Spec(Hardware, "nav_storage", string.Join(", ", info.Disks.Select(d => $"{d.Model} ({Fmt.Bytes(d.SizeBytes)})")));

        foreach (var item in OsSpecs.Concat(Hardware)) item.RefreshLabel();
    }

    protected override void OnSnapshot(SensorSnapshot s) => UpdateUptime();

    private void UpdateUptime()
    {
        var t = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Uptime = t.Days > 0 ? Loc.F("uptime_days", t.Days, t.Hours, t.Minutes) : Loc.F("uptime_hours", t.Hours, t.Minutes);
    }

    /// <summary>Plain-text hardware summary that can be shared on a forum or in a support request.</summary>
    private async void CopySummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"PCUS {AppInfo.Version}");
        foreach (var s in OsSpecs.Concat(Hardware).Where(x => !x.IsMissing))
            sb.AppendLine($"{s.Label}: {s.Value}");
        try
        {
            _actions.CopyText(sb.ToString().TrimEnd());
            SummaryCopied = true;
            _copiedReset?.Cancel();
            _copiedReset = new CancellationTokenSource();
            await Task.Delay(2000, _copiedReset.Token);
            SummaryCopied = false;
        }
        catch (TaskCanceledException) { }
        catch (Exception ex) { Log.Warn("Could not copy summary: " + ex.Message); }
    }

    private static void Spec(ObservableCollection<SpecItem> list, string key, string? value)
        => list.FirstOrDefault(x => x.LabelKey == key)?.Update(value);
}
