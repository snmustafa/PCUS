using System.IO;
using System.Management;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Pcus.Core;

namespace Pcus.Services;

public enum DriverState { UpToDate, Outdated, Missing, Unknown }

/// <summary>
/// One driver row. Versions are shown exactly as the vendor writes them (NVIDIA "591.59", AMD "26.12.1",
/// Intel "32.0.101.9261"). Latest = null means the latest version couldn't be determined (never guessed).
/// </summary>
public sealed record DriverEntry(
    string Group,             // "gpu" or "cpu"
    string Device,            // e.g. "NVIDIA GeForce RTX 3060" or "AMD Ryzen 7 5700X"
    string ComponentKey,      // translation key, e.g. "drv_c_gpu", "drv_c_amd_chipset"
    string? Installed,
    DateTime? InstalledDate,
    string? Latest,
    DateTime? LatestDate,
    DriverState State,
    string Url,               // official vendor page / download
    string? NoteKey,          // optional translation key with an explanation
    string? LatestSourceKey); // "drv_src_nvidia" (live) or "drv_src_list" (PCUS driver list)

public sealed record DriverReport(IReadOnlyList<DriverEntry> Entries, DateTime CheckedAt, string? ListDate, bool Online);

/// <summary>
/// Checks only graphics card and processor/platform (chipset) drivers.
///  • Installed versions: Windows (WMI Win32_VideoController / Win32_PnPSignedDriver, the display adapter
///    registry class key for AMD's package version, and the Programs list for chipset packages).
///  • Latest versions: NVIDIA's own driver lookup service (live). AMD and Intel publish no public API, so their
///    latest versions come from PCUS's driver list (drivers.json in the GitHub repository, refreshed online,
///    with a copy embedded in the exe as a fallback). Every entry links to the official vendor page.
/// </summary>
public static class DriverService
{
    private const string ListUrl = "https://raw.githubusercontent.com/snmustafa/PCUS/main/drivers.json";
    private const string NvidiaGpuDataUrl = "https://raw.githubusercontent.com/ZenitH-AT/nvidia-data/main/gpu-data.json";
    private const string NvidiaLookupUrl = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup";

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"PCUS/{AppInfo.Version} (+https://github.com/snmustafa/PCUS)");
        return http;
    }

    public static async Task<DriverReport> CheckAsync(CancellationToken ct = default)
    {
        var (list, listDate, online) = await LoadListAsync(ct);
        var entries = new List<DriverEntry>();

        // ── Graphics cards ──
        foreach (var gpu in await Task.Run(ReadGpus, ct))
        {
            try { entries.Add(await CheckGpuAsync(gpu, list, ct)); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Warn($"Driver check failed for {gpu.Name}: {ex.Message}");
                entries.Add(new DriverEntry("gpu", gpu.Name, "drv_c_gpu", gpu.DisplayVersion, gpu.Date, null, null,
                    DriverState.Unknown, VendorPage(gpu.Vendor), "drv_note_check_failed", null));
            }
        }

        // ── Processor platform (chipset) ──
        try { entries.AddRange(await Task.Run(() => CheckCpuPlatform(list), ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Chipset driver check failed: " + ex.Message); }

        return new DriverReport(entries, DateTime.Now, listDate, online);
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Graphics cards
    // ═════════════════════════════════════════════════════════════════════════

    private sealed record GpuDriverInfo(string Name, string Vendor, string? DriverVersion, string? DisplayVersion, DateTime? Date,
        bool Missing, string? PnpId, string? RadeonVersion);

    private static List<GpuDriverInfo> ReadGpus()
    {
        var result = new List<GpuDriverInfo>();
        using var searcher = new ManagementObjectSearcher(
            "SELECT Name, PNPDeviceID, DriverVersion, DriverDate, ConfigManagerErrorCode FROM Win32_VideoController");
        searcher.Options.Timeout = TimeSpan.FromSeconds(15);
        foreach (ManagementObject o in searcher.Get())
        {
            using (o)
            {
                string name = (o["Name"] as string)?.Trim() ?? "";
                string pnp = o["PNPDeviceID"] as string ?? "";
                string vendor = pnp.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
                              : pnp.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) ? "AMD"
                              : pnp.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase) ? "Intel"
                              : "";
                // Virtual / remote display adapters (Parsec, RDP, virtual monitors…) are not graphics cards
                if (vendor.Length == 0 || !pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) continue;

                string? version = o["DriverVersion"] as string;
                DateTime? date = o["DriverDate"] is string d && d.Length >= 8 && DateTime.TryParseExact(d[..8], "yyyyMMdd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt) ? dt : null;
                int error = o["ConfigManagerErrorCode"] is uint e ? (int)e : 0;
                // "Microsoft Basic Display Adapter" = the card works without its own driver (no acceleration)
                bool missing = name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                               || name.Contains("Temel Görüntü", StringComparison.OrdinalIgnoreCase)
                               || error is 28 or 1 or 18 or 31 or 37 or 39 or 43 or 52;

                string? radeon = vendor == "AMD" ? ReadRadeonPackageVersion(pnp) : null;
                string? display = vendor switch
                {
                    "NVIDIA" => NvidiaDisplayVersion(version),
                    "AMD" => radeon ?? version,
                    _ => version,
                };
                if (missing)
                {
                    display = null;
                    if (name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || name.Contains("Temel Görüntü", StringComparison.OrdinalIgnoreCase))
                        name = vendor + " " + Loc.T("drv_unknown_gpu");
                }
                result.Add(new GpuDriverInfo(name, vendor, version, display, date, missing, pnp, radeon));
            }
        }
        return result;
    }

    /// <summary>NVIDIA's Windows driver version 32.0.15.9159 → the familiar "591.59" (last 5 digits).</summary>
    public static string? NvidiaDisplayVersion(string? windowsVersion)
    {
        if (string.IsNullOrWhiteSpace(windowsVersion)) return null;
        var parts = windowsVersion.Split('.');
        if (parts.Length < 4) return windowsVersion;
        var digits = (parts[2] + parts[3]).Where(char.IsDigit).ToArray();
        if (digits.Length < 5) return windowsVersion;
        var last5 = new string(digits[^5..]);
        return last5[..3].TrimStart('0').PadLeft(1, '0') + "." + last5[3..];
    }

    /// <summary>AMD Software (Adrenalin) package version, e.g. "26.12.1", from the display adapter's driver key.</summary>
    private static string? ReadRadeonPackageVersion(string pnp)
    {
        try
        {
            var m = Regex.Match(pnp, @"VEN_1002&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase);
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return null;
            string? any = null;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (!int.TryParse(sub, out _)) continue;
                using var key = cls.OpenSubKey(sub);
                if (key?.GetValue("RadeonSoftwareVersion") is not string v || string.IsNullOrWhiteSpace(v)) continue;
                var matching = key.GetValue("MatchingDeviceId") as string ?? "";
                if (m.Success && matching.Contains("dev_" + m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return v.Trim();
                any ??= v.Trim();
            }
            return any;
        }
        catch { return null; }
    }

    private static async Task<DriverEntry> CheckGpuAsync(GpuDriverInfo gpu, JsonObject list, CancellationToken ct)
    {
        if (gpu.Missing)
        {
            var (_, url0, _) = ListItem(list, gpu.Vendor switch { "NVIDIA" => "nvidia", "AMD" => "amd_gpu", _ => "intel_arc" });
            return new DriverEntry("gpu", gpu.Name, "drv_c_gpu", null, null, null, null, DriverState.Missing,
                url0 ?? VendorPage(gpu.Vendor), "drv_note_missing_gpu", null);
        }

        switch (gpu.Vendor)
        {
            case "NVIDIA":
            {
                var live = await NvidiaLatestAsync(gpu.Name, ct);
                if (live is not null)
                    return Make("gpu", gpu.Name, "drv_c_gpu", gpu.DisplayVersion, gpu.Date, live.Value.Version, live.Value.Date,
                        live.Value.Url, null, "drv_src_nvidia");
                var (ver, url, date) = ListItem(list, "nvidia");
                return Make("gpu", gpu.Name, "drv_c_gpu", gpu.DisplayVersion, gpu.Date, ver, date, url ?? VendorPage("NVIDIA"),
                    ver is null ? "drv_note_nvidia_offline" : null, ver is null ? null : "drv_src_list");
            }
            case "AMD":
            {
                bool legacy = IsAmdLegacy(gpu.Name);
                var (ver, url, date) = ListItem(list, legacy ? "amd_gpu_legacy" : "amd_gpu");
                if (gpu.RadeonVersion is null)
                    return new DriverEntry("gpu", gpu.Name, "drv_c_gpu", gpu.DriverVersion, gpu.Date, ver, date, DriverState.Unknown,
                        url ?? VendorPage("AMD"), "drv_note_amd_no_package", ver is null ? null : "drv_src_list");
                return Make("gpu", gpu.Name, "drv_c_gpu", gpu.RadeonVersion, gpu.Date, ver, date, url ?? VendorPage("AMD"),
                    legacy ? "drv_note_amd_legacy" : null, "drv_src_list");
            }
            default:
            {
                string key = IntelGraphicsBranch(gpu.Name);
                var (ver, url, date) = ListItem(list, key);
                string? note = key == "intel_legacy" ? "drv_note_intel_legacy" : null;
                // Intel's 31.x and 32.x branches belong to different hardware generations and can't be compared
                if (ver is not null && gpu.DriverVersion is not null && ver.Split('.')[0] != gpu.DriverVersion.Split('.')[0])
                    return new DriverEntry("gpu", gpu.Name, "drv_c_gpu", gpu.DriverVersion, gpu.Date, ver, date, DriverState.Unknown,
                        url ?? VendorPage("Intel"), "drv_note_intel_branch", "drv_src_list");
                return Make("gpu", gpu.Name, "drv_c_gpu", gpu.DriverVersion, gpu.Date, ver, date, url ?? VendorPage("Intel"), note,
                    ver is null ? null : "drv_src_list");
            }
        }
    }

    /// <summary>Polaris / Vega / older Radeon cards are on AMD's legacy driver track.</summary>
    private static bool IsAmdLegacy(string name)
    {
        if (Regex.IsMatch(name, @"RX\s*[5-9]\d{3}|AI\s*PRO|PRO\s*W[5-9]\d{3}|\d{3,4}M\b", RegexOptions.IgnoreCase)) return false;
        if (name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) || name.Equals("AMD Radeon Graphics", StringComparison.OrdinalIgnoreCase))
            return false; // Ryzen integrated graphics
        return Regex.IsMatch(name, @"RX\s*[45]\d{2}\b|Vega|Radeon\s*VII|R[579]\s|HD\s*\d{4}", RegexOptions.IgnoreCase);
    }

    /// <summary>Which Intel graphics driver package applies.</summary>
    private static string IntelGraphicsBranch(string gpuName)
    {
        if (gpuName.Contains("Arc", StringComparison.OrdinalIgnoreCase)) return "intel_arc";
        string cpu = CpuName() ?? "";
        if (cpu.Contains("Core(TM) Ultra", StringComparison.OrdinalIgnoreCase) || cpu.Contains("Core Ultra", StringComparison.OrdinalIgnoreCase))
            return "intel_arc";
        var gen = Regex.Match(cpu, @"(\d{1,2})th Gen", RegexOptions.IgnoreCase);
        if (gen.Success && int.Parse(gen.Groups[1].Value) >= 11) return "intel_xe";
        if (gpuName.Contains("Iris(R) Xe", StringComparison.OrdinalIgnoreCase) || gpuName.Contains("Iris Xe", StringComparison.OrdinalIgnoreCase))
            return "intel_xe";
        return "intel_legacy";
    }

    // ── NVIDIA live lookup (same public service NVIDIA's driver download page uses) ──

    private static JsonObject? _nvidiaGpuData;

    private static async Task<(string Version, DateTime? Date, string Url)?> NvidiaLatestAsync(string gpuName, CancellationToken ct)
    {
        try
        {
            var data = _nvidiaGpuData ??= await LoadCachedJsonAsync(NvidiaGpuDataUrl, "nvidia-gpu-data.json", TimeSpan.FromDays(7), ct);
            if (data is null) return null;

            string name = Regex.Replace(gpuName, @"^NVIDIA\s+", "", RegexOptions.IgnoreCase).Trim();
            bool notebook = name.Contains("Laptop", StringComparison.OrdinalIgnoreCase) || name.Contains("Max-Q", StringComparison.OrdinalIgnoreCase);
            name = Regex.Replace(name, @"\s*(Laptop GPU|with Max-Q Design|Max-Q)\s*", " ", RegexOptions.IgnoreCase).Trim();
            name = Regex.Replace(name, @"\s+", " ");

            string? pfid = Lookup(data, notebook ? "notebook" : "desktop", name) ?? Lookup(data, notebook ? "desktop" : "notebook", name);
            if (pfid is null)
            {
                Log.Info($"NVIDIA product id not found for '{name}'");
                return null;
            }

            int osId = Environment.OSVersion.Version.Build >= 22000 ? 135 : 57; // Windows 11 / Windows 10 64-bit
            string url = $"{NvidiaLookupUrl}&pfid={pfid}&osID={osId}&languageCode=1033&dch=1&numberOfResults=10";
            using var response = await Http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
            if (json?["IDS"] is not JsonArray ids || ids.Count == 0) return null;

            // Prefer Game Ready (IsCRD = 0), otherwise the newest of any type
            JsonNode? pick = ids.FirstOrDefault(n => Str(n?["downloadInfo"]?["IsCRD"]) == "0") ?? ids[0];
            var info = pick?["downloadInfo"];
            string? version = Str(info?["Version"]);
            if (string.IsNullOrWhiteSpace(version)) return null;
            DateTime? date = DateTime.TryParse(Str(info?["ReleaseDateTime"]), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var d) ? d : null;
            string link = Str(info?["DetailsURL"]) is { Length: > 0 } details && details.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? details
                : Str(info?["DownloadURL"]) is { Length: > 0 } dl && dl.Contains("nvidia.com", StringComparison.OrdinalIgnoreCase) ? dl
                : VendorPage("NVIDIA");
            return (version.Trim(), date, link);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn("NVIDIA driver lookup failed: " + ex.Message);
            return null;
        }
    }

    private static string? Lookup(JsonObject data, string group, string name)
    {
        if (data[group] is not JsonObject g) return null;
        foreach (var kv in g)
            if (kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) return Str(kv.Value);
        return null;
    }

    private static string? Str(JsonNode? node)
    {
        if (node is null) return null;
        try { return node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : node.ToJsonString().Trim('"'); }
        catch { return null; }
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Processor platform: AMD Chipset Software / Intel Chipset Device Software + Management Engine
    // ═════════════════════════════════════════════════════════════════════════

    private static IEnumerable<DriverEntry> CheckCpuPlatform(JsonObject list)
    {
        string cpu = CpuName() ?? "CPU";
        bool amd = cpu.Contains("AMD", StringComparison.OrdinalIgnoreCase);
        bool intel = cpu.Contains("Intel", StringComparison.OrdinalIgnoreCase);
        var result = new List<DriverEntry>();

        if (amd)
        {
            var (installed, date) = FindInstalledProgram(n => n.Equals("AMD Chipset Software", StringComparison.OrdinalIgnoreCase)
                                                              || n.StartsWith("AMD Chipset Software", StringComparison.OrdinalIgnoreCase));
            var (ver, url, ldate) = ListItem(list, "amd_chipset");
            result.Add(installed is null
                ? new DriverEntry("cpu", cpu, "drv_c_amd_chipset", null, null, ver, ldate, DriverState.Missing, url ?? VendorPage("AMD"),
                    "drv_note_chipset_missing", ver is null ? null : "drv_src_list")
                : Make("cpu", cpu, "drv_c_amd_chipset", installed, date, ver, ldate, url ?? VendorPage("AMD"), null, "drv_src_list"));
        }
        else if (intel)
        {
            var (installed, date) = FindInstalledProgram(n => n.StartsWith("Intel(R) Chipset Device Software", StringComparison.OrdinalIgnoreCase)
                                                              || n.StartsWith("Intel Chipset Device Software", StringComparison.OrdinalIgnoreCase));
            var (ver, url, ldate) = ListItem(list, "intel_chipset");
            // Windows ships Intel chipset INF files itself; the separate package is optional, so a missing package isn't an error
            result.Add(installed is null
                ? new DriverEntry("cpu", cpu, "drv_c_intel_chipset", null, null, ver, ldate, DriverState.Unknown, url ?? VendorPage("Intel"),
                    "drv_note_intel_chipset_optional", ver is null ? null : "drv_src_list")
                : Make("cpu", cpu, "drv_c_intel_chipset", installed, date, ver, ldate, url ?? VendorPage("Intel"), null, "drv_src_list"));

            var (meVersion, meDate, meFound) = FindSignedDriver("%Management Engine Interface%");
            var (mver, murl, mdate) = ListItem(list, "intel_me");
            if (meFound)
                result.Add(Make("cpu", cpu, "drv_c_intel_me", meVersion, meDate, mver, mdate, murl ?? VendorPage("Intel"), null, "drv_src_list"));
        }
        return result;
    }

    private static (string? Version, DateTime? Date) FindInstalledProgram(Func<string, bool> match)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    using var key = uninstall.OpenSubKey(sub);
                    if (key?.GetValue("DisplayName") is not string name || !match(name.Trim())) continue;
                    var version = key.GetValue("DisplayVersion") as string;
                    DateTime? date = key.GetValue("InstallDate") is string d && DateTime.TryParseExact(d, "yyyyMMdd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt) ? dt : null;
                    if (!string.IsNullOrWhiteSpace(version)) return (version.Trim(), date);
                }
            }
            catch (Exception ex) { Log.Warn("Programs list could not be read: " + ex.Message); }
        }
        return (null, null);
    }

    private static (string? Version, DateTime? Date, bool Found) FindSignedDriver(string likePattern)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT DeviceName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver WHERE DeviceName LIKE '{likePattern}'");
            searcher.Options.Timeout = TimeSpan.FromSeconds(20);
            foreach (ManagementObject o in searcher.Get())
            {
                using (o)
                {
                    DateTime? date = o["DriverDate"] is string d && d.Length >= 8 && DateTime.TryParseExact(d[..8], "yyyyMMdd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt) ? dt : null;
                    return (o["DriverVersion"] as string, date, true);
                }
            }
        }
        catch (Exception ex) { Log.Warn("Signed driver query failed: " + ex.Message); }
        return (null, null, false);
    }

    private static string? _cpuName;

    private static string? CpuName()
    {
        if (_cpuName is not null) return _cpuName;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            _cpuName = (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch { /* ignore */ }
        return _cpuName;
    }

    // ═════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ═════════════════════════════════════════════════════════════════════════

    private static DriverEntry Make(string group, string device, string component, string? installed, DateTime? installedDate,
        string? latest, DateTime? latestDate, string url, string? note, string? source)
    {
        var state = installed is null ? DriverState.Missing
                  : latest is null ? DriverState.Unknown
                  : CompareVersions(installed, latest) >= 0 ? DriverState.UpToDate
                  : DriverState.Outdated;
        return new DriverEntry(group, device, component, installed, installedDate, latest, latestDate, state, url, note, source);
    }

    /// <summary>Numeric comparison of dotted versions ("25.11.1" &lt; "26.12.1", "591.59" &gt; "566.36").</summary>
    public static int CompareVersions(string a, string b)
    {
        static long[] Parse(string v) => Regex.Matches(v, @"\d+").Select(m => long.TryParse(m.Value, out var n) ? n : 0).ToArray();
        var x = Parse(a);
        var y = Parse(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            long p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
            if (p != q) return p.CompareTo(q);
        }
        return 0;
    }

    private static string VendorPage(string vendor) => vendor switch
    {
        "NVIDIA" => "https://www.nvidia.com/en-us/drivers/",
        "AMD" => "https://www.amd.com/en/support/download/drivers.html",
        _ => "https://www.intel.com/content/www/us/en/support/detect.html",
    };

    private static (string? Version, string? Url, DateTime? Date) ListItem(JsonObject list, string key)
    {
        if (list[key] is not JsonObject item) return (null, null, null);
        string? version = Str(item["version"]);
        string? url = Str(item["url"]);
        // Only official vendor sites are accepted as links (the list is downloaded from the internet)
        if (url is not null && !IsOfficial(url)) url = null;
        DateTime? date = DateTime.TryParse(Str(item["date"]), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : null;
        return (string.IsNullOrWhiteSpace(version) ? null : version.Trim(), url, date);
    }

    public static bool IsOfficial(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        string host = uri.Host.ToLowerInvariant();
        return host is "nvidia.com" or "amd.com" or "intel.com" || host.EndsWith(".nvidia.com") || host.EndsWith(".amd.com") || host.EndsWith(".intel.com");
    }

    /// <summary>Embedded list (always available) and the online one from GitHub (newer wins).</summary>
    private static async Task<(JsonObject List, string? Date, bool Online)> LoadListAsync(CancellationToken ct)
    {
        JsonObject embedded = new();
        try
        {
            await using var stream = typeof(DriverService).Assembly.GetManifestResourceStream("drivers.json");
            if (stream is not null) embedded = JsonNode.Parse(stream) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) { Log.Warn("Embedded driver list unreadable: " + ex.Message); }

        var online = await LoadCachedJsonAsync(ListUrl, "drivers-cache.json", TimeSpan.FromHours(6), ct);
        string? embeddedDate = Str(embedded["updated"]);
        string? onlineDate = online is null ? null : Str(online["updated"]);
        if (online is not null && string.CompareOrdinal(onlineDate ?? "", embeddedDate ?? "") >= 0)
            return (online, onlineDate, true);
        return (embedded, embeddedDate, false);
    }

    /// <summary>Downloads JSON with a disk cache (works offline with the last good copy).</summary>
    private static async Task<JsonObject?> LoadCachedJsonAsync(string url, string cacheName, TimeSpan maxAge, CancellationToken ct)
    {
        var path = Path.Combine(AppPaths.DataFolder, cacheName);
        JsonObject? cached = null;
        try
        {
            if (File.Exists(path))
            {
                cached = JsonNode.Parse(await File.ReadAllTextAsync(path, ct)) as JsonObject;
                if (cached is not null && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < maxAge) return cached;
            }
        }
        catch { cached = null; }

        try
        {
            var text = await Http.GetStringAsync(url, ct);
            if (JsonNode.Parse(text) is JsonObject fresh)
            {
                Directory.CreateDirectory(AppPaths.DataFolder);
                await File.WriteAllTextAsync(path, text, ct);
                return fresh;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Info($"Could not download {url}: {ex.Message}");
        }
        return cached;
    }
}
