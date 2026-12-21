using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pcus.Core;

/// <summary>
/// User settings. Stored in %AppData%\PCUS\settings.json.
/// If the file is corrupt or unreadable, defaults are used (the app never fails to open because of it).
/// </summary>
public sealed class AppSettings
{
    public static AppSettings Current { get; private set; } = new();

    private static string FilePath => Path.Combine(AppPaths.DataFolder, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // ── General ──
    /// <summary>"tr" or "en". English by default; can be changed in Settings.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Settings file version: to migrate settings from older versions once.</summary>
    // Note: if the field is missing from the file it reads as 0 (old version); new settings are set to the current version in Load().
    public int SettingsVersion { get; set; }

    private const int CurrentVersion = 2;
    public bool StartWithWindows { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool Notifications { get; set; } = true;
    /// <summary>Have the first-run tasks (enabling autostart) been done?</summary>
    public bool FirstRunCompleted { get; set; }
    /// <summary>Has the "running in the background" notification been shown once?</summary>
    public bool TrayHintShown { get; set; }
    /// <summary>Has the automatic PawnIO driver install been attempted? (Prevents an endless install loop.)</summary>
    public bool PawnIoInstallAttempted { get; set; }
    /// <summary>Automatic PawnIO repairs attempted (at most 3, then once a day). Reset after a successful repair.</summary>
    public int PawnIoRepairAttempts { get; set; }
    public DateTime? PawnIoLastRepairUtc { get; set; }

    // ── Live usage overlay (top-right indicator) ──
    public bool OverlayEnabled { get; set; } = true;
    public bool OverlayCpuTemp { get; set; } = true;
    public bool OverlayCpuLoad { get; set; } = true;
    public bool OverlayGpuTemp { get; set; } = true;
    public bool OverlayGpuLoad { get; set; } = true;
    public bool OverlayRam { get; set; } = true;
    /// <summary>"TopRight", "TopLeft", "BottomRight", "BottomLeft".</summary>
    public string OverlayPosition { get; set; } = "TopRight";
    /// <summary>Background opacity in percent (the text itself stays fully readable).</summary>
    public int OverlayOpacity { get; set; } = 55;
    /// <summary>Text size in points: 11 (small), 12 (normal), 14 (large).</summary>
    public int OverlayFontSize { get; set; } = 12;

    // ── Account (Google / GitHub sign-in, settings backup) ──
    public bool CloudAutoBackup { get; set; } = true;

    // ── Refresh ──
    public int RefreshMs { get; set; } = 1000;

    [JsonIgnore]
    public TimeSpan RefreshInterval => TimeSpan.FromMilliseconds(Math.Clamp(RefreshMs, 500, 10000));

    /// <summary>History length kept for charts.</summary>
    [JsonIgnore]
    public TimeSpan HistoryLength => TimeSpan.FromMinutes(5);

    [JsonIgnore]
    public int HistoryPoints => Math.Max(10, (int)(HistoryLength.TotalMilliseconds / RefreshInterval.TotalMilliseconds));

    // ── Temperature thresholds (°C): below Warn is normal, Warn to Hot is warm, Hot and above is hot ──
    public double CpuTempWarn { get; set; } = 70;
    public double CpuTempHot { get; set; } = 85;
    public double GpuTempWarn { get; set; } = 75;
    public double GpuTempHot { get; set; } = 85;
    public double DiskTempWarn { get; set; } = 55;
    public double DiskTempHot { get; set; } = 65;
    public double BoardTempWarn { get; set; } = 60;
    public double BoardTempHot { get; set; } = 75;

    // ── Usage / fill thresholds (%) ──
    public double UsageWarn { get; set; } = 75;
    public double UsageHot { get; set; } = 90;

    // ── SSD health thresholds (%): warn below this ──
    public double HealthWarn { get; set; } = 70;
    public double HealthCritical { get; set; } = 40;

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                if (loaded is not null)
                {
                    if (loaded.SettingsVersion < 2)
                    {
                        // 0.5: the default language became English (earlier versions started in Turkish)
                        loaded.Language = "en";
                        loaded.SettingsVersion = CurrentVersion;
                        loaded.Save();
                    }
                    loaded.Validate();
                    Current = loaded;
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Could not read settings, using defaults", ex);
            try { File.Copy(FilePath, FilePath + ".corrupt", overwrite: true); } catch { /* ignore */ }
        }
        Current = new AppSettings { SettingsVersion = CurrentVersion };
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            // Write to a temp file first, then replace: the settings file isn't corrupted if power fails while writing
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
            if (ReferenceEquals(this, Current)) Saved?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Settings could not be saved", ex);
        }
    }

    /// <summary>Fixes meaningless values from manual edits or older versions.</summary>
    private void Validate()
    {
        if (Language is not ("tr" or "en")) Language = "en";
        RefreshMs = Math.Clamp(RefreshMs, 500, 10000);
        static (double, double) Fix(double warn, double hot, double dw, double dh)
            => warn is > 20 and < 120 && hot is > 20 and < 125 && warn < hot ? (warn, hot) : (dw, dh);
        (CpuTempWarn, CpuTempHot) = Fix(CpuTempWarn, CpuTempHot, 70, 85);
        (GpuTempWarn, GpuTempHot) = Fix(GpuTempWarn, GpuTempHot, 75, 85);
        (DiskTempWarn, DiskTempHot) = Fix(DiskTempWarn, DiskTempHot, 55, 65);
        (BoardTempWarn, BoardTempHot) = Fix(BoardTempWarn, BoardTempHot, 60, 75);
        if (OverlayPosition is not ("TopRight" or "TopLeft" or "BottomRight" or "BottomLeft")) OverlayPosition = "TopRight";
        OverlayOpacity = Math.Clamp(OverlayOpacity, 20, 95);
        OverlayFontSize = Math.Clamp(OverlayFontSize, 10, 16);
    }

    /// <summary>Raised after every successful save (e.g. to schedule a cloud backup).</summary>
    public static event Action? Saved;

    /// <summary>Replaces the current settings (restore from a cloud backup). Machine-specific values are kept.</summary>
    public static void Replace(AppSettings restored)
    {
        var cur = Current;
        restored.FirstRunCompleted = cur.FirstRunCompleted;
        restored.TrayHintShown = cur.TrayHintShown;
        restored.PawnIoInstallAttempted = cur.PawnIoInstallAttempted;
        restored.PawnIoRepairAttempts = cur.PawnIoRepairAttempts;
        restored.PawnIoLastRepairUtc = cur.PawnIoLastRepairUtc;
        restored.StartWithWindows = cur.StartWithWindows; // the startup task belongs to this computer
        restored.SettingsVersion = CurrentVersion;
        restored.Validate();
        Current = restored;
        restored.Save();
    }

    /// <summary>The settings that are backed up (machine-specific values are left out).</summary>
    public string ToBackupJson()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(this, JsonOptions))!.AsObject();
        foreach (var key in new[] { nameof(FirstRunCompleted), nameof(TrayHintShown), nameof(PawnIoInstallAttempted), nameof(PawnIoRepairAttempts),
                                    nameof(PawnIoLastRepairUtc), nameof(StartWithWindows) })
            node.Remove(key);
        node["BackupApp"] = "PCUS";
        node["BackupDate"] = DateTime.UtcNow.ToString("o");
        return node.ToJsonString(JsonOptions);
    }

    public static AppSettings? FromBackupJson(string json)
    {
        try
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)?.AsObject();
            if (node is null || node["BackupApp"]?.ToString() != "PCUS") return null;
            return node.Deserialize<AppSettings>(JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Warn("Backup could not be read: " + ex.Message);
            return null;
        }
    }
}

/// <summary>Status level of a value (mapped to colors).</summary>
public enum Level
{
    Unknown,
    Good,
    Warning,
    Critical,
}

public static class Levels
{
    public static Level FromTemp(double? value, double warn, double hot)
        => value is null ? Level.Unknown : value >= hot ? Level.Critical : value >= warn ? Level.Warning : Level.Good;

    public static Level FromUsage(double? value)
    {
        var s = AppSettings.Current;
        return value is null ? Level.Unknown : value >= s.UsageHot ? Level.Critical : value >= s.UsageWarn ? Level.Warning : Level.Good;
    }

    public static Level FromHealth(double? value)
    {
        var s = AppSettings.Current;
        return value is null ? Level.Unknown : value < s.HealthCritical ? Level.Critical : value < s.HealthWarn ? Level.Warning : Level.Good;
    }

    public static string TempLabel(Level level) => level switch
    {
        Level.Good => Loc.T("lvl_good"),
        Level.Warning => Loc.T("lvl_warn"),
        Level.Critical => Loc.T("lvl_hot"),
        _ => Loc.T("lvl_unknown"),
    };
}

/// <summary>Formatting helpers. Returns a clear phrase instead of a made-up value when there's no value. Formats for the selected language.</summary>
public static class Fmt
{
    public const string None = "—";
    public static string NoData => Loc.T("no_data");
    public static string Unsupported => Loc.T("unsupported");

    private static CultureInfo C => Loc.Culture;

    public static string Temp(double? v) => v is null ? None : string.Format(C, "{0:0} °C", v);

    /// <summary>"%45" in Turkish, "45%" in English.</summary>
    public static string Percent(double? v)
        => v is null ? None : Loc.IsTurkish ? string.Format(C, "%{0:0}", v) : string.Format(C, "{0:0}%", v);

    public static string Number(double? v) => v is null ? None : string.Format(C, "{0:0}", v);
    public static string Ghz(double? mhz) => mhz is null ? None : string.Format(C, "{0:0.00} GHz", mhz / 1000.0);
    public static string Mhz(double? mhz) => mhz is null ? None : string.Format(C, "{0:0} MHz", mhz);
    public static string Watt(double? w) => w is null ? None : string.Format(C, w < 100 ? "{0:0.0} W" : "{0:0} W", w);
    public static string Rpm(double? v) => v is null ? None : string.Format(C, "{0:N0} RPM", v);
    public static string Volt(double? v) => v is null ? None : string.Format(C, "{0:0.000} V", v);

    /// <summary>Writes a byte value as GB/TB in base 1024 (same as Windows).</summary>
    public static string Bytes(double? bytes)
    {
        if (bytes is null) return None;
        double b = bytes.Value;
        const double gb = 1024d * 1024 * 1024;
        const double tb = gb * 1024;
        if (b >= tb) return string.Format(C, "{0:0.00} TB", b / tb);
        if (b >= gb * 100) return string.Format(C, "{0:0} GB", b / gb);
        if (b >= gb) return string.Format(C, "{0:0.0} GB", b / gb);
        return string.Format(C, "{0:0} MB", b / (1024 * 1024));
    }

    public static string MegaBytes(double? mb) => mb is null ? None : Bytes(mb * 1024 * 1024);

    public static string Or(string? value, string? fallback = null)
        => string.IsNullOrWhiteSpace(value) ? fallback ?? NoData : value.Trim();
}
