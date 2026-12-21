using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Pcus.Core;

namespace Pcus.Services;

/// <summary>Health of the PawnIO kernel driver, checked step by step (registry → service → device).</summary>
public sealed record PawnIoState(
    bool Installed,
    Version? Version,
    bool ServiceExists,
    bool ServiceRunning,
    bool DeviceOpens,
    int? ServiceStartError)
{
    /// <summary>The driver is usable: the device can be opened.</summary>
    public bool Healthy => DeviceOpens;

    /// <summary>Translation key describing the state (Settings page and banners).</summary>
    public string StatusKey =>
        DeviceOpens ? "pawn_ok"
        : ServiceStartError == 1275 || ServiceStartError == 577 ? "pawn_blocked"
        : ServiceExists && !ServiceRunning ? "pawn_stopped"
        : Installed && !ServiceExists ? "pawn_broken"
        : Installed ? "pawn_no_device"
        : "pawn_missing";
}

public enum PawnIoRepairResult { Ok, RebootRequired, Failed, NotEmbedded }

/// <summary>
/// PawnIO sensor driver. LibreHardwareMonitor needs it for CPU temperature/voltage/power (AMD SMN, Intel MSR)
/// and for the motherboard sensor chip.
///
/// Problems seen in the wild and handled here:
///  • Not installed                        → silent install of the embedded official installer.
///  • Installed, but the driver service is stopped (e.g. after a failed update) → the service is started.
///  • Registry says installed, but no service/device exists (installer only staged the driver, or the
///    device node was removed)            → reinstall with the official installer, which creates the device node.
///  • Driver blocked by Windows (error 1275/577: Memory Integrity / Smart App Control / AV policy)
///                                         → reported clearly; reinstalling can't fix this.
///  • Install finished with 3010           → a restart is needed before the device appears.
/// </summary>
public static class PawnIo
{
    private const string ResourceName = "PawnIO_setup.exe";
    private const string ServiceName = "PawnIO";

    /// <summary>Older PawnIO versions lack functions that LibreHardwareMonitor 0.9.6 modules use.</summary>
    public static readonly Version MinimumVersion = new(2, 0, 0);

    public static bool IsEmbedded => typeof(PawnIo).Assembly.GetManifestResourceInfo(ResourceName) is not null;

    public static bool IsInstalled() => InstalledVersion() is not null || ServiceExists();

    public static Version? InstalledVersion()
    {
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
                if (key?.GetValue("DisplayVersion") is string s && Version.TryParse(s, out var v)) return v;
                if (key is not null) return new Version(0, 0);
            }
        }
        catch (Exception ex) { Log.Warn("PawnIO version could not be read: " + ex.Message); }
        return null;
    }

    public static PawnIoState GetState()
    {
        var version = InstalledVersion();
        var (exists, running) = QueryService();
        bool device = CanOpenDevice();
        return new PawnIoState(version is not null || exists, version, exists, running, device, _lastStartError);
    }

    /// <summary>Same check LibreHardwareMonitor does before loading its modules.</summary>
    public static bool CanOpenDevice()
    {
        try
        {
            using var handle = CreateFile(@"\\?\GLOBALROOT\Device\PawnIO", GenericRead | GenericWrite, FileShareRead | FileShareWrite,
                IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            return !handle.IsInvalid;
        }
        catch { return false; }
    }

    /// <summary>
    /// Repairs the driver in the least invasive way that works: start the service, otherwise (re)install.
    /// Waits until the device really opens.
    /// </summary>
    public static async Task<PawnIoRepairResult> RepairAsync()
    {
        var state = GetState();
        Log.Info($"PawnIO repair requested. State: installed={state.Installed} v={state.Version} service={state.ServiceExists} " +
                 $"running={state.ServiceRunning} device={state.DeviceOpens}");
        if (state.Healthy && (state.Version is null || state.Version >= MinimumVersion)) return PawnIoRepairResult.Ok;

        // 1) Installed and up to date, only the service is stopped: starting it is enough
        if (state.ServiceExists && !state.ServiceRunning && (state.Version is null || state.Version >= MinimumVersion))
        {
            if (TryStartService() && await WaitForDeviceAsync(TimeSpan.FromSeconds(5)))
            {
                Log.Info("PawnIO service started");
                return PawnIoRepairResult.Ok;
            }
            if (_lastStartError is 1275 or 577)
            {
                Log.Warn($"Windows blocks the PawnIO driver (error {_lastStartError})");
                return PawnIoRepairResult.Failed;
            }
        }

        // 2) Missing, outdated, or broken: run the official installer (it also creates the device node)
        var install = await InstallAsync();
        if (install is PawnIoRepairResult.NotEmbedded or PawnIoRepairResult.Failed) return install;

        if (await WaitForDeviceAsync(TimeSpan.FromSeconds(15))) return PawnIoRepairResult.Ok;

        // The installer finished but the device isn't there yet: try starting the service once more
        if (TryStartService() && await WaitForDeviceAsync(TimeSpan.FromSeconds(5))) return PawnIoRepairResult.Ok;

        Log.Warn($"PawnIO device still not available after install (start error {_lastStartError?.ToString() ?? "none"})");
        return install == PawnIoRepairResult.RebootRequired || _lastStartError is null
            ? PawnIoRepairResult.RebootRequired
            : PawnIoRepairResult.Failed;
    }

    private static async Task<bool> WaitForDeviceAsync(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            if (CanOpenDevice()) return true;
            await Task.Delay(500);
        }
        return CanOpenDevice();
    }

    /// <summary>Runs the embedded official installer silently ("-install -silent", the documented switches).</summary>
    private static async Task<PawnIoRepairResult> InstallAsync()
    {
        if (!IsEmbedded)
        {
            Log.Warn("PawnIO installer is not embedded in the exe");
            return PawnIoRepairResult.NotEmbedded;
        }

        var folder = Path.Combine(Path.GetTempPath(), "PCUS");
        var setup = Path.Combine(folder, $"PawnIO_setup_{Guid.NewGuid():N}.exe");
        try
        {
            Directory.CreateDirectory(folder);
            await using (var resource = typeof(PawnIo).Assembly.GetManifestResourceStream(ResourceName)!)
            await using (var file = File.Create(setup))
                await resource.CopyToAsync(file);

            Log.Info("Starting silent PawnIO install");
            using var process = Process.Start(new ProcessStartInfo(setup, "-install -silent")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = folder,
            });
            if (process is null) return PawnIoRepairResult.Failed;

            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                Log.Error("PawnIO install timed out");
                return CanOpenDevice() ? PawnIoRepairResult.Ok : PawnIoRepairResult.Failed;
            }

            Log.Info($"PawnIO install finished, exit code {process.ExitCode}");
            return process.ExitCode switch
            {
                0 => PawnIoRepairResult.Ok,
                3010 or 1641 => PawnIoRepairResult.RebootRequired,
                _ => CanOpenDevice() ? PawnIoRepairResult.Ok : PawnIoRepairResult.Failed,
            };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log.Warn("PawnIO install was cancelled at the UAC prompt");
            return PawnIoRepairResult.Failed;
        }
        catch (Exception ex)
        {
            Log.Error("PawnIO install failed", ex);
            return PawnIoRepairResult.Failed;
        }
        finally
        {
            // The installer may still be locked for a moment
            _ = Task.Run(async () => { await Task.Delay(5000); try { File.Delete(setup); } catch { /* ignore */ } });
        }
    }

    // ── Service control (advapi32; avoids an extra NuGet package) ───────────

    private static int? _lastStartError;

    private static bool ServiceExists() => QueryService().Exists;

    private static (bool Exists, bool Running) QueryService()
    {
        IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
        try
        {
            scm = OpenSCManager(null, null, ScManagerConnect);
            if (scm == IntPtr.Zero) return (false, false);
            svc = OpenService(scm, ServiceName, ServiceQueryStatus);
            if (svc == IntPtr.Zero) return (false, false);
            var status = new ServiceStatus();
            if (!QueryServiceStatus(svc, ref status)) return (true, false);
            return (true, status.CurrentState == ServiceRunningState);
        }
        catch { return (false, false); }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) CloseServiceHandle(scm);
        }
    }

    private static bool TryStartService()
    {
        IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
        try
        {
            scm = OpenSCManager(null, null, ScManagerConnect);
            if (scm == IntPtr.Zero) return false;
            svc = OpenService(scm, ServiceName, ServiceStart | ServiceQueryStatus);
            if (svc == IntPtr.Zero) return false;
            if (StartService(svc, 0, null))
            {
                _lastStartError = null;
                return true;
            }
            int error = Marshal.GetLastWin32Error();
            if (error == 1056) { _lastStartError = null; return true; } // already running
            _lastStartError = error;
            Log.Warn($"PawnIO service could not be started: {new Win32Exception(error).Message} ({error})");
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn("PawnIO service start failed: " + ex.Message);
            return false;
        }
        finally
        {
            if (svc != IntPtr.Zero) CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) CloseServiceHandle(scm);
        }
    }

    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint FileShareRead = 1, FileShareWrite = 2, OpenExisting = 3;
    private const uint ScManagerConnect = 0x0001, ServiceQueryStatus = 0x0004, ServiceStart = 0x0010;
    private const uint ServiceRunningState = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, ref ServiceStatus status);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartService(IntPtr service, int argc, string[]? argv);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
