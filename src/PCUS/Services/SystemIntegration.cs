using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;
using Pcus.Core;
using Microsoft.Win32;

namespace Pcus.Services;

public static class AppInfo
{
    public static string Version { get; } =
        Assembly.GetEntryAssembly()?.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    /// <summary>Full path of the running exe (correct for single-file publish too).</summary>
    public static string ExePath { get; } = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PCUS.exe");
}

/// <summary>Opening links and folders.</summary>
public static class Shell
{
    /// <summary>
    /// Opens a link in the default browser. Because the app runs as administrator, starting the browser directly
    /// would run it as administrator too (some browsers refuse that). Opening via explorer.exe makes the browser
    /// start with normal user rights.
    /// </summary>
    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + url + "\"") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open link via explorer ({url}): {ex.Message}");
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex2) { Log.Error("Could not open link: " + url, ex2); }
        }
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Error("Could not open folder: " + path, ex); }
    }
}

/// <summary>
/// Automatic start with Windows.
/// The app requests administrator rights, so the classic "Run" registry key doesn't work (Windows doesn't start
/// programs that need elevation from there at sign-in). A Task Scheduler task set to "run with highest privileges"
/// is used instead; this way no UAC prompt appears at sign-in either.
/// </summary>
public static class AutoStart
{
    private const string TaskName = "PCUS";

    public static bool IsEnabled() => RunSchtasks($"/Query /TN \"{TaskName}\"", out _) == 0;

    public static bool Enable()
    {
        string? xmlPath = null;
        try
        {
            var user = WindowsIdentity.GetCurrent().Name;
            var exe = AppInfo.ExePath;
            var dir = Path.GetDirectoryName(exe) ?? "";
            string E(string s) => SecurityElement.Escape(s) ?? s;

            // Note: ExecutionTimeLimit PT0S = no time limit. With the default (72 hours) Windows would close the app after 3 days.
            // Battery settings off: start and keep running on battery power on laptops.
            var xml = $"""
                <?xml version="1.0" encoding="UTF-16"?>
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo>
                    <Description>PCUS - starts hardware monitoring when you sign in to Windows.</Description>
                  </RegistrationInfo>
                  <Triggers>
                    <LogonTrigger>
                      <Enabled>true</Enabled>
                      <UserId>{E(user)}</UserId>
                      <Delay>PT8S</Delay>
                    </LogonTrigger>
                  </Triggers>
                  <Principals>
                    <Principal id="Author">
                      <UserId>{E(user)}</UserId>
                      <LogonType>InteractiveToken</LogonType>
                      <RunLevel>HighestAvailable</RunLevel>
                    </Principal>
                  </Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <AllowHardTerminate>true</AllowHardTerminate>
                    <StartWhenAvailable>false</StartWhenAvailable>
                    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                    <IdleSettings>
                      <StopOnIdleEnd>false</StopOnIdleEnd>
                      <RestartOnIdle>false</RestartOnIdle>
                    </IdleSettings>
                    <AllowStartOnDemand>true</AllowStartOnDemand>
                    <Enabled>true</Enabled>
                    <Hidden>false</Hidden>
                    <RunOnlyIfIdle>false</RunOnlyIfIdle>
                    <WakeToRun>false</WakeToRun>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>6</Priority>
                  </Settings>
                  <Actions Context="Author">
                    <Exec>
                      <Command>{E(exe)}</Command>
                      <Arguments>--tray</Arguments>
                      <WorkingDirectory>{E(dir)}</WorkingDirectory>
                    </Exec>
                  </Actions>
                </Task>
                """;

            xmlPath = Path.Combine(Path.GetTempPath(), "pcus-task.xml");
            File.WriteAllText(xmlPath, xml, Encoding.Unicode); // schtasks expects UTF-16
            var code = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F", out var output);
            if (code != 0) Log.Error($"Could not create autostart task (code {code}): {output}");
            else Log.Info("Autostart enabled: " + exe);
            return code == 0;
        }
        catch (Exception ex)
        {
            Log.Error("Could not enable autostart", ex);
            return false;
        }
        finally
        {
            try { if (xmlPath is not null) File.Delete(xmlPath); } catch { /* ignore */ }
        }
    }

    public static bool Disable()
    {
        if (!IsEnabled()) return true;
        var code = RunSchtasks($"/Delete /TN \"{TaskName}\" /F", out var output);
        if (code != 0) Log.Error($"Could not delete autostart task (code {code}): {output}");
        return code == 0;
    }

    /// <summary>
    /// If the exe was moved to another folder, the task points to the old path and won't run at sign-in. Checked and fixed on every launch.
    /// </summary>
    public static void EnsureCurrentPath()
    {
        try
        {
            if (RunSchtasks($"/Query /TN \"{TaskName}\" /XML", out var xml) != 0) return;
            if (!xml.Contains(SecurityElement.Escape(AppInfo.ExePath) ?? AppInfo.ExePath, StringComparison.OrdinalIgnoreCase))
            {
                Log.Info("Exe location changed, updating autostart task");
                Enable();
            }
        }
        catch (Exception ex) { Log.Warn("Could not check autostart path: " + ex.Message); }
    }

    private static int RunSchtasks(string args, out string output)
    {
        output = "";
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return -1;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return -2; }
            output = stdout.Result + stderr.Result;
            return p.ExitCode;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }
}

