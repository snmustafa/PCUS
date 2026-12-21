using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using Pcus.Core;
using Pcus.Models;
using Pcus.Services;
using Pcus.ViewModels;
using Microsoft.Win32;
using Drawing = System.Drawing;

namespace Pcus;

public partial class App : Application
{
    private const string MutexName = "PCUS_TekOrnek_5B1E";
    private const string ShowEventName = "PCUS_PencereyiGoster_5B1E";
    private const string ExitEventName = "PCUS_Kapan_5B1E";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _exitEvent;
    private HardwareMonitorService? _monitor;
    private TrayService? _tray;
    private MainWindow? _window;
    private MainViewModel? _viewModel;
    private Views.OverlayWindow? _overlay;
    private bool _exiting;
    private bool _isAdmin;
    private int _snapshotCount;
    private readonly Dictionary<string, DateTime> _lastAlert = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        // Unexpected errors: log first, keep the app alive if possible
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Unhandled exception", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Unobserved task exception", a.Exception); a.SetObserved(); };
        DispatcherUnhandledException += OnUnhandledException;

        // Single instance: if PCUS is already running (e.g. in the tray), no new copy opens; the existing window comes to front.
        // "--replace": after an update, the new version closes the running old version and takes its place.
        bool replace = e.Args.Any(a => a.Equals("--replace", StringComparison.OrdinalIgnoreCase));
        _mutex = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst && replace)
        {
            try { using var ev = EventWaitHandle.OpenExisting(ExitEventName); ev.Set(); } catch { /* an older version may not support this */ }
            try { isFirst = _mutex.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { isFirst = true; } // the old copy exited without closing cleanly
        }
        if (!isFirst)
        {
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { /* the first instance may be closing */ }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        new Thread(() =>
        {
            var handles = new WaitHandle[] { _showEvent, _exitEvent };
            while (true)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (_exiting) break;
                if (signaled == 0) Dispatcher.InvokeAsync(ShowMainWindow);
                else { Dispatcher.InvokeAsync(ExitApp); break; }
            }
        }) { IsBackground = true, Name = "PCUS single instance" }.Start();

        AppSettings.Load();
        Loc.Instance.SetLanguage(AppSettings.Current.Language);
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));
        Log.Info($"PCUS {AppInfo.Version} started · {RuntimeInformation.OSDescription} · {AppInfo.ExePath} · {string.Join(' ', e.Args)}");

        base.OnStartup(e);

        bool startHidden = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        _isAdmin = IsAdministrator();

        _monitor = new HardwareMonitorService();
        var actions = new AppActions { CopyText = CopyText, RepairDriverAsync = RepairDriverAsync, ApplyOverlay = ApplyOverlay,
                                   SettingsRestored = OnSettingsRestored };
        _viewModel = new MainViewModel(_monitor, new DispatcherSynchronizationContext(Dispatcher), _isAdmin, actions);

        _window = new MainWindow { DataContext = _viewModel };
        _window.Closing += OnWindowClosing;
        MainWindow = _window;

        CreateTray();

        _monitor.SnapshotReady += s => Dispatcher.InvokeAsync(() => OnSnapshot(s));
        // Some sensors report broken values after sleep / hibernation: reopen them
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        if (!startHidden) _window.Show();
        else _viewModel.SetWindowHidden(true);
        _monitor.Start();
        ApplyOverlay();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        if (startHidden) Dispatcher.InvokeAsync(async () => { await Task.Delay(15000); if (_window?.IsVisible != true) ScheduleTrim(); });

        _ = Task.Run(FirstRunAndMaintenance);
    }

    // ── System tray ─────────────────────────────────────────────────────────

    private void CreateTray()
    {
        try
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            Drawing.Icon icon;
            var resource = GetResourceStream(new Uri("pack://application:,,,/Assets/pcus.ico"));
            icon = resource is not null ? new Drawing.Icon(resource.Stream) : Drawing.SystemIcons.Application;

            _tray = new TrayService(icon);
            _tray.OpenRequested += ShowMainWindow;
            _tray.ExitRequested += ExitApp;
            _tray.AutoStartToggled += enable => _ = SetAutoStartAsync(enable);
            _tray.OverlayToggled += enable =>
            {
                AppSettings.Current.OverlayEnabled = enable;
                AppSettings.Current.Save();
                ApplyOverlay();
                _viewModel?.Settings.RefreshOverlay();
            };
        }
        catch (Exception ex)
        {
            // If the tray can't be created (e.g. Explorer isn't running) the app continues with a normal window
            Log.Error("Could not create tray icon", ex);
            _tray = null;
            if (_window is not null && !_window.IsVisible) _window.Show();
        }
    }

    private async Task SetAutoStartAsync(bool enable)
    {
        var ok = await Task.Run(() => enable ? AutoStart.Enable() : AutoStart.Disable());
        if (ok)
        {
            AppSettings.Current.StartWithWindows = enable;
            AppSettings.Current.Save();
        }
        _viewModel?.Settings.RefreshAutoStart();
    }

    private void ShowMainWindow()
    {
        if (_window is null || _exiting) return;
        _viewModel?.SetWindowHidden(false);
        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        // Windows may refuse focus if another window is in front: bring to front with a brief topmost toggle
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Focus();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting) return;
        if (AppSettings.Current.CloseToTray && _tray is not null)
        {
            e.Cancel = true;
            _window?.Hide();
            _viewModel?.SetWindowHidden(true);
            ScheduleTrim();
            if (!AppSettings.Current.TrayHintShown)
            {
                _tray.ShowBalloon(Loc.T("tray_bg_title"), Loc.T("tray_bg_text"));
                AppSettings.Current.TrayHintShown = true;
                AppSettings.Current.Save();
            }
            return;
        }
        e.Cancel = true;
        ExitApp();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        Log.Info("PCUS shutting down");
        try { _window?.Close(); } catch { /* already closing */ }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        try { _overlay?.Close(); } catch { /* ignore */ }
        try { _tray?.Dispose(); } catch { /* ignore */ }
        try { _monitor?.Dispose(); } catch { /* ignore */ }
        try { _showEvent?.Set(); _showEvent?.Dispose(); _exitEvent?.Dispose(); } catch { /* ignore */ }
        try { _mutex?.ReleaseMutex(); } catch { /* not owned */ }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Log.Info("Resumed from sleep, sensors will be reopened");
            _monitor?.RequestReopen();
        }
    }

    // ── Live usage overlay ──────────────────────────────────────────────────

    /// <summary>Shows, hides or restyles the overlay to match the settings.</summary>
    private void ApplyOverlay()
    {
        try
        {
            if (AppSettings.Current.OverlayEnabled)
            {
                if (_overlay is null)
                {
                    _overlay = new Views.OverlayWindow();
                    _overlay.Show();
                    if (_monitor?.Latest is { } latest) _overlay.Update(latest);
                    else _overlay.Visibility = Visibility.Hidden; // no data yet: don't show an empty box
                }
                else
                {
                    _overlay.ApplySettings();
                    if (_monitor?.Latest is { } latest) _overlay.Update(latest);
                }
            }
            else if (_overlay is not null)
            {
                _overlay.Close();
                _overlay = null;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Overlay could not be updated", ex);
        }
    }

    private void OnSettingsRestored()
    {
        Loc.Instance.SetLanguage(AppSettings.Current.Language);
        ApplyOverlay();
        _viewModel?.Settings.ReloadAll();
        Log.Info("Settings restored from cloud backup");
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        => Dispatcher.InvokeAsync(() => _overlay?.Reposition());

    // ── Live data: tray tooltip, alerts, driver check ───────────────────────

    private void OnSnapshot(SensorSnapshot s)
    {
        _tray?.UpdateTooltip(s);
        _overlay?.Update(s);
        if (_window?.IsVisible == true) _viewModel?.Settings.UpdateResources();
        CheckAlerts(s);

        // The processor's own sensor gives no temperature after the first readings: check the PawnIO driver
        // step by step and repair it automatically if something is wrong (not only on first run).
        if (++_snapshotCount == 4 && _isAdmin && s.Cpu?.TemperatureSource != "cpu")
            _ = CheckDriverAsync(s.Cpu?.TemperatureSource);
    }

    private async Task CheckDriverAsync(string? currentSource)
    {
        try
        {
            var state = await Task.Run(PawnIo.GetState);
            Log.Info($"CPU temperature source: {currentSource ?? "none"} · PawnIO: {state.StatusKey} v{state.Version} " +
                     $"service={state.ServiceExists}/{state.ServiceRunning} device={state.DeviceOpens}");
            bool outdated = state.Version is { } v && v > new Version(0, 0) && v < PawnIo.MinimumVersion;
            if (state.Healthy && !outdated)
            {
                // Driver is fine: this CPU simply doesn't expose its temperature to LibreHardwareMonitor.
                // A backup source (motherboard, HWiNFO, Core Temp…) is used if available.
                return;
            }

            var st = AppSettings.Current;
            bool allowed = st.PawnIoRepairAttempts < 3 || st.PawnIoLastRepairUtc is null
                           || DateTime.UtcNow - st.PawnIoLastRepairUtc > TimeSpan.FromDays(1);
            if (!allowed || !PawnIo.IsEmbedded)
            {
                _viewModel?.SetDriverStatus(state.StatusKey == "pawn_blocked" ? "pawnio_blocked" : "pawnio_missing");
                return;
            }
            st.PawnIoRepairAttempts++;
            st.PawnIoLastRepairUtc = DateTime.UtcNow;
            st.Save();
            await RepairDriverAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Driver check failed", ex);
        }
    }

    private void CheckAlerts(SensorSnapshot s)
    {
        var st = AppSettings.Current;
        if (!st.Notifications || _tray is null) return;

        if (s.Cpu?.Temperature is double cpu && cpu >= st.CpuTempHot)
            Alert("cpu", Loc.F("alert_cpu", Fmt.Temp(cpu)));

        if (s.Gpus.FirstOrDefault()?.Temperature is double gpu && gpu >= st.GpuTempHot)
            Alert("gpu", Loc.F("alert_gpu", Fmt.Temp(gpu)));
    }

    /// <summary>Don't show the same alert more than once every 10 minutes.</summary>
    private void Alert(string key, string text)
    {
        if (_lastAlert.TryGetValue(key, out var last) && DateTime.Now - last < TimeSpan.FromMinutes(10)) return;
        _lastAlert[key] = DateTime.Now;
        _tray?.ShowBalloon(Loc.T("alert_title"), text, warning: true);
        Log.Warn("Alert: " + text);
    }

    private async Task<PawnIoRepairResult> RepairDriverAsync()
    {
        _viewModel?.SetDriverStatus("pawnio_installing");
        var result = await PawnIo.RepairAsync();
        switch (result)
        {
            case PawnIoRepairResult.Ok:
                AppSettings.Current.PawnIoRepairAttempts = 0;
                AppSettings.Current.Save();
                _monitor?.RequestReopen();
                _viewModel?.SetDriverStatus("pawnio_done");
                await Task.Delay(8000);
                _viewModel?.SetDriverStatus(null);
                break;
            case PawnIoRepairResult.RebootRequired:
                _viewModel?.SetDriverStatus("pawnio_reboot");
                break;
            default:
                _viewModel?.SetDriverStatus(PawnIo.GetState().StatusKey == "pawn_blocked" ? "pawnio_blocked" : "pawnio_failed");
                break;
        }
        _viewModel?.Settings.RefreshDriverState();
        return result;
    }

    // ── First run and maintenance ───────────────────────────────────────────

    private void FirstRunAndMaintenance()
    {
        try
        {
            var st = AppSettings.Current;
            if (!st.FirstRunCompleted)
            {
                // Start with Windows by default on first run
                if (st.StartWithWindows && !AutoStart.Enable()) st.StartWithWindows = false;
                st.FirstRunCompleted = true;
                st.Save();
                Dispatcher.InvokeAsync(() => _viewModel?.Settings.RefreshAutoStart());
            }
            else if (st.StartWithWindows)
            {
                // If the exe was moved, update the startup task to the new location
                AutoStart.EnsureCurrentPath();
            }
        }
        catch (Exception ex)
        {
            Log.Error("First-run tasks failed", ex);
        }
    }

    // ── Memory: return unused memory to Windows while in the tray ───────────

    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr process);

    private DispatcherTimer? _trimTimer;

    private void ScheduleTrim()
    {
        // Once when the UI goes idle after the page is unloaded, then every 3 minutes while in the tray
        Dispatcher.InvokeAsync(TrimMemory, DispatcherPriority.ApplicationIdle);
        _trimTimer ??= new DispatcherTimer(TimeSpan.FromMinutes(3), DispatcherPriority.Background, (_, _) =>
        {
            if (_window?.IsVisible == true) { _trimTimer?.Stop(); return; }
            TrimMemory();
        }, Dispatcher);
        _trimTimer.Start();
    }

    private static void TrimMemory()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            EmptyWorkingSet(self.Handle);
        }
        catch (Exception ex) { Log.Warn("Could not release memory: " + ex.Message); }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static void CopyText(string text)
    {
        // If the clipboard is locked by another app, retry at short intervals
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetText(text); return; }
            catch (COMException) { Thread.Sleep(60); }
        }
        throw new InvalidOperationException("Clipboard unavailable");
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI error", e.Exception);
        e.Handled = true;
        // Avoid a cascade of error dialogs: show only the first one
        if (_errorShown) return;
        _errorShown = true;
        MessageBox.Show(Loc.F("err_unexpected", e.Exception.Message, Log.FilePath), "PCUS",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private bool _errorShown;
}
