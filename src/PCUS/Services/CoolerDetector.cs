using System.Text.RegularExpressions;
using Pcus.Core;
using Pcus.Models;

namespace Pcus.Services;

public enum CoolerKind { Liquid, Controller, PumpOnly, Unknown }

/// <summary>Cooler info to show in the UI. The source is always stated.</summary>
public sealed record CoolerResult(CoolerKind Kind, string Title, string Detail);

/// <summary>
/// Detects the CPU cooler.
/// Only devices that identify themselves over USB/sensors can be recognized reliably in software.
/// Tower air coolers expose no interface, so their brand/model is never guessed.
/// </summary>
public static class CoolerDetector
{
    // Known AIO / controller families that identify themselves by name over USB
    private static readonly Regex KnownAio = new(
        @"Kraken|Capellix|iCUE\s*(H\d{2,3}|LINK)|Corsair\s+(H\d{2,3}i|Hydro)|Commander\s*(Pro|Core|XT)|" +
        @"ROG\s*(RYUJIN|RYUO|STRIX\s*LC)|CORELIQUID|Galahad|Hydroshift|" +
        @"Cooler\s*Master.*(ML|PL)\d{3}|MasterLiquid|DeepCool.*(LT|LS|LQ)\d{3}|" +
        @"Thermaltake.*(Floe|TH\d{3})|Aquacomputer|Aquaero|EK-?Loop|Lian\s*Li.*Hydro",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<string> FindUsbCoolers(IEnumerable<string> pnpNames)
        => pnpNames.Where(n => KnownAio.IsMatch(n)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();

    public static CoolerResult Detect(IReadOnlyList<CoolerDevice> lhmCoolers, IReadOnlyList<string> usbCoolers, BoardSensors board)
    {
        // 1) A device LibreHardwareMonitor supports directly (most reliable)
        if (lhmCoolers.Count > 0)
        {
            var c = lhmCoolers[0];
            bool liquid = c.Pumps.Count > 0 || c.LiquidTemp is not null || Regex.IsMatch(c.Name, "Kraken|AIO|Liquid|Pump", RegexOptions.IgnoreCase);
            return new CoolerResult(
                liquid ? CoolerKind.Liquid : CoolerKind.Controller,
                c.Name,
                Loc.T(liquid ? "cooler_liquid_device" : "cooler_ctrl_device"));
        }

        // 2) A USB AIO that appears by name in Device Manager
        if (usbCoolers.Count > 0)
        {
            return new CoolerResult(CoolerKind.Liquid, usbCoolers[0], Loc.T("cooler_liquid_usb"));
        }

        // 3) A pump spinning on a "Pump" / "AIO" motherboard header: liquid cooling for sure, model unknown
        var pump = board.Pumps.FirstOrDefault(p => p.Value > 0);
        if (pump is not null)
        {
            return new CoolerResult(CoolerKind.PumpOnly, Loc.T("cooler_pump_title"), Loc.F("cooler_pump_detail", pump.Name));
        }

        // 4) Not detected
        return new CoolerResult(CoolerKind.Unknown, Loc.T("cooler_unknown_title"), Loc.T("cooler_unknown_detail"));
    }
}
