using System.Text.RegularExpressions;
using Pcus.Core;

namespace Pcus.Services;

/// <summary>Determines the graphics card's board partner and fan count.</summary>
public static class GpuBoardInfo
{
    // PCI subsystem vendor IDs (PCI-SIG registry)
    private static readonly Dictionary<string, string> Partners = new(StringComparer.OrdinalIgnoreCase)
    {
        ["10DE"] = "NVIDIA",
        ["1002"] = "AMD",
        ["8086"] = "Intel",
        ["1043"] = "ASUS",
        ["1462"] = "MSI",
        ["1458"] = "GIGABYTE",
        ["3842"] = "EVGA",
        ["19DA"] = "ZOTAC",
        ["1569"] = "Palit",
        ["10B0"] = "Gainward",
        ["196E"] = "PNY",
        ["1B4C"] = "GALAX / KFA2",
        ["7377"] = "Colorful",
        ["1DA2"] = "Sapphire",
        ["148C"] = "PowerColor",
        ["1682"] = "XFX",
        ["1849"] = "ASRock",
        ["174B"] = "Sapphire",
        ["1028"] = "Dell",
        ["103C"] = "HP",
        ["17AA"] = "Lenovo",
        ["1025"] = "Acer",
    };

    /// <summary>"PCI\VEN_10DE&amp;DEV_2786&amp;SUBSYS_88A01043&amp;REV_A1" → ("ASUS", false)</summary>
    public static (string? Partner, bool IsReference) PartnerFromPnpId(string pnpId)
    {
        var m = Regex.Match(pnpId, @"SUBSYS_([0-9A-F]{4})([0-9A-F]{4})", RegexOptions.IgnoreCase);
        var ven = Regex.Match(pnpId, @"VEN_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (!m.Success) return (null, false);

        var subVendor = m.Groups[2].Value.ToUpperInvariant();
        var chipVendor = ven.Success ? ven.Groups[1].Value.ToUpperInvariant() : null;
        var partner = Partners.TryGetValue(subVendor, out var p) ? p : null;
        // If the subsystem vendor equals the chip vendor, it's a reference / Founders Edition design
        bool reference = chipVendor is not null && subVendor == chipVendor;
        return (partner, reference);
    }

    /// <summary>
    /// Determines the fan count for the drawing. The source is stated explicitly; a guess is never presented as fact.
    /// </summary>
    public static FanCountResult ResolveFanCount(string? gpuName, int fanSensorCount, bool isReference, bool isIntegrated)
    {
        if (isIntegrated) return new FanCountResult(0, FanCountSource.Integrated);

        // 1) If the card reports each fan separately (most current NVIDIA cards), it's exact
        if (fanSensorCount >= 2) return new FanCountResult(Math.Min(fanSensorCount, 3), FanCountSource.Sensors);

        // 2) The fan count of reference / Founders Edition designs is known
        if (isReference && gpuName is not null)
        {
            var n = gpuName.ToUpperInvariant();
            if (Regex.IsMatch(n, @"RTX\s*[2345]0\d0")) return new FanCountResult(2, FanCountSource.ReferenceDesign);
            if (Regex.IsMatch(n, @"GTX\s*10\d0|RX\s*5[67]00|RX\s*VEGA")) return new FanCountResult(1, FanCountSource.ReferenceDesign);
            if (Regex.IsMatch(n, @"RX\s*(6[89]\d0|79\d0|90[67]0)")) return new FanCountResult(3, FanCountSource.ReferenceDesign);
            if (Regex.IsMatch(n, @"RX\s*(6[67]\d0|7[67]00)")) return new FanCountResult(2, FanCountSource.ReferenceDesign);
        }

        // 3) Unknown: a representative two-fan drawing, clearly labeled as "representative"
        return new FanCountResult(2, FanCountSource.Unknown);
    }
}

public enum FanCountSource { Sensors, ReferenceDesign, Unknown, Integrated }

public sealed record FanCountResult(int Count, FanCountSource Source)
{
    public string Description => Source switch
    {
        FanCountSource.Sensors => Loc.F("fan_src_sensor", Count),
        FanCountSource.ReferenceDesign => Loc.F("fan_src_ref", Count),
        FanCountSource.Integrated => Loc.T("fan_src_igpu"),
        _ => Loc.T("fan_src_unknown"),
    };
}
