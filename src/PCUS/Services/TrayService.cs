using Pcus.Core;
using Pcus.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Pcus.Services;

/// <summary>
/// PCUS icon in the bottom-right of the taskbar (notification area).
/// Shows CPU, GPU and RAM values on hover; offers a right-click menu; shows alert balloons.
/// </summary>
public sealed class TrayService : IDisposable
{
    // Windows notification area tooltips can be at most 127 characters; .NET throws if exceeded.
    private const int MaxTooltip = 127;

    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _open;
    private readonly Forms.ToolStripMenuItem _autoStart;
    private readonly Forms.ToolStripMenuItem _overlay;
    private readonly Forms.ToolStripMenuItem _exit;

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action<bool>? AutoStartToggled;
    public event Action<bool>? OverlayToggled;

    public TrayService(Drawing.Icon icon)
    {
        _open = new Forms.ToolStripMenuItem();
        _open.Font = new Drawing.Font(_open.Font, Drawing.FontStyle.Bold);
        _open.Click += (_, _) => OpenRequested?.Invoke();

        _autoStart = new Forms.ToolStripMenuItem();
        _autoStart.Click += (_, _) => AutoStartToggled?.Invoke(!_autoStart.Checked);

        _overlay = new Forms.ToolStripMenuItem();
        _overlay.Click += (_, _) => OverlayToggled?.Invoke(!_overlay.Checked);

        _exit = new Forms.ToolStripMenuItem();
        _exit.Click += (_, _) => ExitRequested?.Invoke();

        _menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        _menu.Items.AddRange(new Forms.ToolStripItem[] { _open, new Forms.ToolStripSeparator(), _overlay, _autoStart, new Forms.ToolStripSeparator(), _exit });
        _menu.Opening += (_, _) =>
        {
            _autoStart.Checked = AppSettings.Current.StartWithWindows;
            _overlay.Checked = AppSettings.Current.OverlayEnabled;
        };

        _icon = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "PCUS",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke(); };

        UpdateTexts();
        Loc.Changed += UpdateTexts;
    }

    private void UpdateTexts()
    {
        _open.Text = Loc.T("tray_open");
        _autoStart.Text = Loc.T("set_autostart");
        _overlay.Text = Loc.T("ov_title");
        _exit.Text = Loc.T("tray_exit");
    }

    /// <summary>Updates the tooltip text with the latest readings.</summary>
    public void UpdateTooltip(SensorSnapshot? s)
    {
        if (s is null) return;
        try
        {
            var gpu = s.Gpus.FirstOrDefault();
            var lines = new List<string> { "PCUS" };
            lines.Add($"CPU  {Fmt.Temp(s.Cpu?.Temperature)}  ·  {Fmt.Percent(s.Cpu?.Load)}");
            if (gpu is not null) lines.Add($"GPU  {Fmt.Temp(gpu.Temperature)}  ·  {Fmt.Percent(gpu.Load)}");
            lines.Add($"RAM  {Fmt.Percent(s.Memory.Load)}");
            var text = string.Join("\n", lines);
            _icon.Text = text.Length > MaxTooltip ? text[..MaxTooltip] : text;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not update tray tooltip: " + ex.Message);
        }
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        try
        {
            _icon.ShowBalloonTip(6000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            // Skip silently if Focus Assist / notifications are off
            Log.Warn("Could not show notification: " + ex.Message);
        }
    }

    public void Dispose()
    {
        Loc.Changed -= UpdateTexts;
        // If disposed without hiding, the icon stays as a "ghost" in the taskbar until hovered
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
