using Pcus.Core;
using Pcus.Services;
using Pcus.Views;

int failed = 0, passed = 0;
void Check(string name, bool ok, string detail = "")
{
    if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + name + " " + detail); }
}

// Version comparison
Check("cmp1", DriverService.CompareVersions("25.11.1", "26.12.1") < 0);
Check("cmp2", DriverService.CompareVersions("591.59", "566.36") > 0);
Check("cmp3", DriverService.CompareVersions("8.11.26.148", "8.11.26.148") == 0);
Check("cmp4", DriverService.CompareVersions("32.0.101.9261", "32.0.101.7092") > 0);
Check("cmp5", DriverService.CompareVersions("10.1.20658.8883", "10.1.20658") > 0);
Check("cmp6", DriverService.CompareVersions("26.12.1", "26.12.1.0") == 0);

// NVIDIA display version
Check("nv1", DriverService.NvidiaDisplayVersion("32.0.15.9159") == "591.59", DriverService.NvidiaDisplayVersion("32.0.15.9159") ?? "null");
Check("nv2", DriverService.NvidiaDisplayVersion("31.0.15.6636") == "566.36");
Check("nv3", DriverService.NvidiaDisplayVersion("27.21.14.5671") == "456.71");
Check("nv4", DriverService.NvidiaDisplayVersion(null) is null);

// Official links only
Check("url1", DriverService.IsOfficial("https://www.nvidia.com/en-us/drivers/"));
Check("url2", DriverService.IsOfficial("https://www.amd.com/en/support"));
Check("url3", DriverService.IsOfficial("https://downloadmirror.intel.com/x.exe"));
Check("url4", !DriverService.IsOfficial("http://www.amd.com/"));
Check("url5", !DriverService.IsOfficial("https://amd.com.evil.example/"));
Check("url6", !DriverService.IsOfficial("https://evilnvidia.com/"));

// Embedded/online driver list is valid JSON with https vendor links
var listPath = Path.Combine(AppContext.BaseDirectory, "../../../../../drivers.json");
var list = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(listPath))!.AsObject();
foreach (var key in new[] { "nvidia", "amd_gpu", "amd_gpu_legacy", "amd_chipset", "intel_arc", "intel_xe", "intel_legacy", "intel_chipset", "intel_me" })
{
    var item = list[key]?.AsObject();
    Check("list " + key, item is not null && DriverService.IsOfficial(item["url"]?.ToString() ?? ""), key);
}
Check("list same", File.ReadAllText(listPath) == File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../src/PCUS/Assets/drivers.json")));

// Overlay text
var st = new AppSettings();
var loc = Loc.Instance;
loc.SetLanguage("tr");
Check("ov tr", OverlayText.Preview(st) == "CPU 55°C · %5  |  GPU 48°C · %12  |  RAM %42", OverlayText.Preview(st));
loc.SetLanguage("en");
Check("ov en", OverlayText.Preview(st) == "CPU 55°C · 5%  |  GPU 48°C · 12%  |  RAM 42%", OverlayText.Preview(st));
st.OverlayCpuLoad = false; st.OverlayGpuTemp = false; st.OverlayRam = false;
Check("ov custom", OverlayText.Preview(st) == "CPU 55°C  |  GPU 12%", OverlayText.Preview(st));
st.OverlayCpuTemp = false; st.OverlayGpuLoad = false;
Check("ov empty", OverlayText.Preview(st) == "");
Check("ov null", OverlayText.Build(null, st).Count == 0);

// Settings backup round trip (machine-specific fields are not exported)
var a = new AppSettings { OverlayEnabled = true, OverlayOpacity = 75, OverlayPosition = "BottomLeft", FirstRunCompleted = true, StartWithWindows = true };
var json = a.ToBackupJson();
Check("bk1", !json.Contains("FirstRunCompleted") && !json.Contains("StartWithWindows") && json.Contains("\"BackupApp\""));
var b = AppSettings.FromBackupJson(json);
Check("bk2", b is not null && b.OverlayEnabled && b.OverlayOpacity == 75 && b.OverlayPosition == "BottomLeft");
Check("bk3", AppSettings.FromBackupJson("{\"Language\":\"tr\"}") is null);
Check("bk4", AppSettings.FromBackupJson("not json") is null);

// Every translation key has both languages
Check("loc", Loc.MissingKeys().Count == 0, string.Join(",", Loc.MissingKeys()));

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
