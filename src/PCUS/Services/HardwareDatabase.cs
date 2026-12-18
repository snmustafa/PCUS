using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Pcus.Services;

/// <summary>
/// Model family table for info Windows APIs don't provide (architecture, process node, GPU memory bus).
/// Only families known for certain (desktop/laptop) match; unmatched models return null and the UI shows
/// "Not available". No guesses are made.
/// </summary>
public static class HardwareDatabase
{
    public sealed record CpuArch(string Architecture, string? Process);

    // Order matters: more specific patterns first
    private static readonly (Regex Pattern, CpuArch Arch)[] CpuTable =
    {
        // ── AMD Ryzen (desktop and known laptop families) ──
        (R(@"RYZEN AI (?:MAX\+? )?\d+ (?:HX |PRO )?3\d\d"), new("Zen 5 (Strix Point)", "TSMC 4 nm")),
        (R(@"RYZEN [3579] 9\d{3}(X3D|X|F)?(?![A-Z])"), new("Zen 5 (Granite Ridge)", "TSMC 4 nm")),
        (R(@"RYZEN [3579] 8[5-7]00G"), new("Zen 4 (Phoenix)", "TSMC 4 nm")),
        (R(@"RYZEN [3579] 7[4-9][05]0(X3D|X|F)?(?![A-Z])"), new("Zen 4 (Raphael)", "TSMC 5 nm")),
        (R(@"RYZEN [3579] 7[4-9]45HX"), new("Zen 4 (Dragon Range)", "TSMC 5 nm")),
        (R(@"RYZEN [3579] 7[4-9]40(HS|H|U)"), new("Zen 4 (Phoenix)", "TSMC 4 nm")),
        (R(@"RYZEN [3579] 5[5-9]\d0(X3D|XT|X|GT|G|F)?(?![A-Z])"), new("Zen 3", "TSMC 7 nm")),
        (R(@"RYZEN [3579] 5[6-9]00(HS|HX|H)"), new("Zen 3 (Cezanne)", "TSMC 7 nm")),
        (R(@"RYZEN [3579] 3[24]00G"), new("Zen+ (Picasso)", "GlobalFoundries 12 nm")),
        (R(@"RYZEN [3579] 3[1-9]\d0(XT|X)?(?![A-Z])"), new("Zen 2 (Matisse)", "TSMC 7 nm")),
        (R(@"RYZEN [3579] 2[24]00G"), new("Zen (Raven Ridge)", "GlobalFoundries 14 nm")),
        (R(@"RYZEN [3579] 2\d{3}X?(?![A-Z])"), new("Zen+ (Pinnacle Ridge)", "GlobalFoundries 12 nm")),
        (R(@"RYZEN [3579] 1\d{3}X?(?![A-Z])"), new("Zen (Summit Ridge)", "GlobalFoundries 14 nm")),

        // ── Intel ──
        (R(@"ULTRA [579] 2\d\dV"), new("Lunar Lake", "TSMC N3B")),
        (R(@"ULTRA [579] 2\d\d(KF|K|F|T|HX)?(?![A-Z])"), new("Arrow Lake", "TSMC N3B")),
        (R(@"ULTRA [579] 1\d\d(H|U)"), new("Meteor Lake", "Intel 4")),
        (R(@"I[3579]-14\d{3}"), new("Raptor Lake Refresh", "Intel 7")),
        (R(@"I[3579]-13\d{3}"), new("Raptor Lake", "Intel 7")),
        (R(@"I[3579]-12\d{3}"), new("Alder Lake", "Intel 7")),
        (R(@"I[3579]-11\d{2}G\d"), new("Tiger Lake", "Intel 10 nm SuperFin")),
        (R(@"I[3579]-11\d{3}H"), new("Tiger Lake-H", "Intel 10 nm SuperFin")),
        (R(@"I[3579]-11\d{3}(KF|K|F|T)?(?![A-Z])"), new("Rocket Lake", "Intel 14 nm")),
        (R(@"I[3579]-10\d{2}G\d"), new("Ice Lake", "Intel 10 nm")),
        (R(@"I[3579]-10\d{3}"), new("Comet Lake", "Intel 14 nm")),
        (R(@"I[3579]-9\d{3}(KF|K|F|T)?(?![A-Z])"), new("Coffee Lake Refresh", "Intel 14 nm")),
        (R(@"I[3579]-8\d{3}(K|T)?(?![A-Z])"), new("Coffee Lake", "Intel 14 nm")),
    };

    public static CpuArch? LookupCpu(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Normalize(name);
        foreach (var (pattern, arch) in CpuTable)
            if (pattern.IsMatch(n)) return arch;
        return null;
    }

    // Desktop sockets, used when the BIOS doesn't report a meaningful socket name.
    // Only desktop model patterns (laptop chips with H/U/HX/HS suffixes are soldered and never match).
    private static readonly (Regex Pattern, string Socket)[] SocketTable =
    {
        (R(@"RYZEN [3579] 9\d{3}(X3D|X|F)?(?![A-Z])"), "AM5"),
        (R(@"RYZEN [3579] 8[5-7]00(GT|G|F)?(?![A-Z])"), "AM5"),
        (R(@"RYZEN [3579] 7[4-9][05]0(X3D|X|F)?(?![A-Z])"), "AM5"),
        (R(@"RYZEN [3579] 5[1-9]\d0(X3D|XT|X|GT|G|F)?(?![A-Z])"), "AM4"),
        (R(@"RYZEN [3579] 4[1-7]00(G|GE)?(?![A-Z])"), "AM4"),
        (R(@"RYZEN [3579] [123]\d{3}(XT|X|GE|G|AF)?(?![A-Z])"), "AM4"),
        (R(@"ULTRA [579] 2\d\d(KF|K|F|T)?(?![A-Z])"), "LGA1851"),
        (R(@"I[3579]-1[234]\d{3}(KS|KF|K|F|T)?(?![A-Z])"), "LGA1700"),
        (R(@"I[3579]-1[01]\d{3}(KF|K|F|T)?(?![A-Z])"), "LGA1200"),
        (R(@"I[3579]-[89]\d{3}(KF|K|F|T)?(?![A-Z])"), "LGA1151"),
    };

    public static string? LookupSocket(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Normalize(name);
        foreach (var (pattern, socket) in SocketTable)
            if (pattern.IsMatch(n)) return socket;
        return null;
    }

    // ─────────────────────────────────────────────────────────────────────────

    public sealed record GpuArch(string Architecture, string? Process, string DirectX);

    private static readonly (Regex Pattern, GpuArch Arch)[] GpuArchTable =
    {
        (R(@"RTX \d*\s*50\d0"), new("Blackwell", "TSMC 4N", "DirectX 12 Ultimate (12_2)")),
        (R(@"RTX \d*\s*40\d0"), new("Ada Lovelace", "TSMC 4N", "DirectX 12 Ultimate (12_2)")),
        (R(@"RTX \d*\s*30\d0"), new("Ampere", "Samsung 8 nm", "DirectX 12 Ultimate (12_2)")),
        (R(@"RTX \d*\s*20\d0|GTX 16\d0"), new("Turing", "TSMC 12 nm", "DirectX 12 Ultimate (12_2)")),
        (R(@"GTX 10[5-8]0|GTX 1030|TITAN XP?\b"), new("Pascal", null, "DirectX 12 (12_1)")),
        (R(@"RX 9\d{3}"), new("RDNA 4", "TSMC 4 nm", "DirectX 12 Ultimate (12_2)")),
        (R(@"RX 7\d{3}"), new("RDNA 3", null, "DirectX 12 Ultimate (12_2)")),
        (R(@"RX 6\d{3}"), new("RDNA 2", null, "DirectX 12 Ultimate (12_2)")),
        (R(@"RX 5\d{3}"), new("RDNA", "TSMC 7 nm", "DirectX 12 (12_1)")),
        (R(@"RX [45][5-9]0\b"), new("Polaris", "GlobalFoundries 14 nm", "DirectX 12 (12_0)")),
        (R(@"ARC.*\bA\d{3}"), new("Xe-HPG (Alchemist)", "TSMC 6 nm", "DirectX 12 Ultimate (12_2)")),
        (R(@"ARC.*\bB\d{3}"), new("Xe2 (Battlemage)", "TSMC 5 nm", "DirectX 12 Ultimate (12_2)")),
    };

    public static GpuArch? LookupGpuArch(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Normalize(name);
        foreach (var (pattern, arch) in GpuArchTable)
            if (pattern.IsMatch(n)) return arch;
        return null;
    }

    /// <summary>Reference memory specs. Bandwidth = bus width / 8 × data rate.</summary>
    public sealed record GpuMemory(string Type, int BusBits, double Gbps)
    {
        public double BandwidthGBs => BusBits / 8.0 * Gbps;
    }

    // Model name (upper case, spaces normalized) → memory. More specific names first.
    // MinGb/MaxGb: for models sold under the same name with different memory layouts (e.g. RTX 3060 8 GB = 128-bit).
    private static readonly (Regex Pattern, double MinGb, double MaxGb, GpuMemory Mem)[] GpuMemTable =
    {
        // NVIDIA RTX 50
        (R(@"RTX 5090\b"), 0, 99, new("GDDR7", 512, 28)),
        (R(@"RTX 5080\b"), 0, 99, new("GDDR7", 256, 30)),
        (R(@"RTX 5070 TI\b"), 0, 99, new("GDDR7", 256, 28)),
        (R(@"RTX 5070\b"), 0, 99, new("GDDR7", 192, 28)),
        (R(@"RTX 5060 TI\b"), 0, 99, new("GDDR7", 128, 28)),
        (R(@"RTX 5060\b"), 0, 99, new("GDDR7", 128, 28)),
        // NVIDIA RTX 40
        (R(@"RTX 4090\b"), 0, 99, new("GDDR6X", 384, 21)),
        (R(@"RTX 4080 SUPER\b"), 0, 99, new("GDDR6X", 256, 23)),
        (R(@"RTX 4080\b"), 0, 99, new("GDDR6X", 256, 22.4)),
        (R(@"RTX 4070 TI SUPER\b"), 0, 99, new("GDDR6X", 256, 21)),
        (R(@"RTX 4070 TI\b"), 0, 99, new("GDDR6X", 192, 21)),
        (R(@"RTX 4070 SUPER\b"), 0, 99, new("GDDR6X", 192, 21)),
        (R(@"RTX 4070\b"), 0, 99, new("GDDR6X", 192, 21)),
        (R(@"RTX 4060 TI\b"), 0, 99, new("GDDR6", 128, 18)),
        (R(@"RTX 4060\b"), 0, 99, new("GDDR6", 128, 17)),
        // NVIDIA RTX 30
        (R(@"RTX 3090 TI\b"), 0, 99, new("GDDR6X", 384, 21)),
        (R(@"RTX 3090\b"), 0, 99, new("GDDR6X", 384, 19.5)),
        (R(@"RTX 3080 TI\b"), 0, 99, new("GDDR6X", 384, 19)),
        (R(@"RTX 3080\b"), 11, 99, new("GDDR6X", 384, 19)),
        (R(@"RTX 3080\b"), 0, 11, new("GDDR6X", 320, 19)),
        (R(@"RTX 3070 TI\b"), 0, 99, new("GDDR6X", 256, 19)),
        (R(@"RTX 3070\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 3060 TI\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 3060\b"), 10, 99, new("GDDR6", 192, 15)),
        (R(@"RTX 3060\b"), 0, 10, new("GDDR6", 128, 15)),
        (R(@"RTX 3050\b"), 7, 99, new("GDDR6", 128, 14)),
        // NVIDIA RTX 20 / GTX 16 / GTX 10
        (R(@"RTX 2080 TI\b"), 0, 99, new("GDDR6", 352, 14)),
        (R(@"RTX 2080 SUPER\b"), 0, 99, new("GDDR6", 256, 15.5)),
        (R(@"RTX 2080\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 2070 SUPER\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 2070\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 2060 SUPER\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RTX 2060\b"), 0, 7, new("GDDR6", 192, 14)),
        (R(@"GTX 1660 TI\b"), 0, 99, new("GDDR6", 192, 12)),
        (R(@"GTX 1660 SUPER\b"), 0, 99, new("GDDR6", 192, 14)),
        (R(@"GTX 1660\b"), 0, 99, new("GDDR5", 192, 8)),
        (R(@"GTX 1080 TI\b"), 0, 99, new("GDDR5X", 352, 11)),
        (R(@"GTX 1080\b"), 0, 99, new("GDDR5X", 256, 10)),
        (R(@"GTX 1070 TI\b"), 0, 99, new("GDDR5", 256, 8)),
        (R(@"GTX 1070\b"), 0, 99, new("GDDR5", 256, 8)),
        (R(@"GTX 1060\b"), 0, 99, new("GDDR5", 192, 8)),
        (R(@"GTX 1050 TI\b"), 0, 99, new("GDDR5", 128, 7)),
        // AMD RX 9000 / 7000 / 6000 / 5000 / Polaris
        (R(@"RX 9070 XT\b"), 0, 99, new("GDDR6", 256, 20)),
        (R(@"RX 9070\b"), 0, 99, new("GDDR6", 256, 20)),
        (R(@"RX 9060 XT\b"), 0, 99, new("GDDR6", 128, 20)),
        (R(@"RX 7900 XTX\b"), 0, 99, new("GDDR6", 384, 20)),
        (R(@"RX 7900 XT\b"), 0, 99, new("GDDR6", 320, 20)),
        (R(@"RX 7900 GRE\b"), 0, 99, new("GDDR6", 256, 18)),
        (R(@"RX 7800 XT\b"), 0, 99, new("GDDR6", 256, 19.5)),
        (R(@"RX 7700 XT\b"), 0, 99, new("GDDR6", 192, 18)),
        (R(@"RX 7600 XT\b"), 0, 99, new("GDDR6", 128, 18)),
        (R(@"RX 7600\b"), 0, 99, new("GDDR6", 128, 18)),
        (R(@"RX 6950 XT\b"), 0, 99, new("GDDR6", 256, 18)),
        (R(@"RX 6900 XT\b"), 0, 99, new("GDDR6", 256, 16)),
        (R(@"RX 6800 XT\b"), 0, 99, new("GDDR6", 256, 16)),
        (R(@"RX 6800\b"), 0, 99, new("GDDR6", 256, 16)),
        (R(@"RX 6750 XT\b"), 0, 99, new("GDDR6", 192, 18)),
        (R(@"RX 6700 XT\b"), 0, 99, new("GDDR6", 192, 16)),
        (R(@"RX 6650 XT\b"), 0, 99, new("GDDR6", 128, 17.5)),
        (R(@"RX 6600 XT\b"), 0, 99, new("GDDR6", 128, 16)),
        (R(@"RX 6600\b"), 0, 99, new("GDDR6", 128, 14)),
        (R(@"RX 6500 XT\b"), 0, 99, new("GDDR6", 64, 18)),
        (R(@"RX 5700 XT\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RX 5700\b"), 0, 99, new("GDDR6", 256, 14)),
        (R(@"RX 5500 XT\b"), 0, 99, new("GDDR6", 128, 14)),
        (R(@"RX 580\b"), 0, 99, new("GDDR5", 256, 8)),
        (R(@"RX 570\b"), 0, 99, new("GDDR5", 256, 7)),
    };

    /// <summary>Laptop GPU variants are not in the table because their memory layout can differ.</summary>
    public static GpuMemory? LookupGpuMemory(string? name, double? vramMb)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = Normalize(name);
        if (n.Contains("LAPTOP") || n.Contains("MOBILE") || n.Contains("MAX-Q")) return null;
        double gb = (vramMb ?? 0) / 1024.0;
        foreach (var (pattern, min, max, mem) in GpuMemTable)
        {
            if (!pattern.IsMatch(n)) continue;
            if (vramMb is null && (min > 0 || max < 99)) return null; // can't be told apart without knowing the memory size
            if (gb >= min && gb < max) return mem;
        }
        return null;
    }

    // ─────────────────────────────────────────────────────────────────────────

    [DllImport("vulkan-1.dll", EntryPoint = "vkEnumerateInstanceVersion")]
    private static extern int VkEnumerateInstanceVersion(out uint version);

    private static string? _vulkan;
    private static bool _vulkanChecked;

    /// <summary>Highest API version supported by the installed Vulkan loader (e.g. "1.3.280"). null if none.</summary>
    public static string? VulkanVersion()
    {
        if (_vulkanChecked) return _vulkan;
        _vulkanChecked = true;
        try
        {
            if (VkEnumerateInstanceVersion(out var v) == 0)
                _vulkan = string.Create(CultureInfo.InvariantCulture, $"{(v >> 22) & 0x7F}.{(v >> 12) & 0x3FF}.{v & 0xFFF}");
        }
        catch
        {
            // no vulkan-1.dll (driver doesn't support Vulkan) or only a Vulkan 1.0 loader
            _vulkan = null;
        }
        return _vulkan;
    }

    private static Regex R(string pattern) => new(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>"NVIDIA GeForce RTX 4070 Ti SUPER" → "NVIDIA GEFORCE RTX 4070 TI SUPER"; (R)/(TM) removed.</summary>
    private static string Normalize(string s)
        => Regex.Replace(s.ToUpperInvariant().Replace("(R)", "").Replace("(TM)", "").Replace("™", "").Replace("®", ""), @"\s+", " ").Trim();
}
