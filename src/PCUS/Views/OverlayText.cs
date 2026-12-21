using Pcus.Core;
using Pcus.Models;

namespace Pcus.Views;

/// <summary>Builds the overlay text parts (separate from the window so it can be tested and previewed in Settings).</summary>
public static class OverlayText
{
    public sealed record Part(string Label, string Value);

    public static IReadOnlyList<Part> Build(SensorSnapshot? s, AppSettings st)
    {
        var parts = new List<Part>();
        if (s is null) return parts;

        if (st.OverlayCpuTemp || st.OverlayCpuLoad)
            parts.Add(new Part("CPU", Join(st.OverlayCpuTemp ? Temp(s.Cpu?.Temperature) : null, st.OverlayCpuLoad ? Pct(s.Cpu?.Load) : null)));

        var gpu = s.Gpus.FirstOrDefault();
        if (gpu is not null && (st.OverlayGpuTemp || st.OverlayGpuLoad))
            parts.Add(new Part("GPU", Join(st.OverlayGpuTemp ? Temp(gpu.Temperature) : null, st.OverlayGpuLoad ? Pct(gpu.Load) : null)));

        if (st.OverlayRam)
            parts.Add(new Part("RAM", Pct(s.Memory.Load)));
        return parts;
    }

    /// <summary>Example text with fixed values (Settings preview).</summary>
    public static string Preview(AppSettings st)
    {
        var demo = new SensorSnapshot(DateTime.Now,
            new CpuSensors("CPU", 5, 55, null, null, null, null, Array.Empty<NamedValue>(), Array.Empty<NamedValue>(), Array.Empty<CpuCore>()),
            new[] { new GpuSensors("GPU", "", false, 48, null, 12, null, null, null, null, null, Array.Empty<double>(), null) },
            new MemorySensors(null, null, 42), Array.Empty<StorageSensors>(),
            new BoardSensors(null, Array.Empty<NamedValue>(), Array.Empty<NamedValue>(), Array.Empty<NamedValue>()),
            Array.Empty<CoolerDevice>(), true);
        var parts = Build(demo, st);
        return parts.Count == 0 ? "" : string.Join("  |  ", parts.Select(p => p.Label + " " + p.Value));
    }

    private static string Join(string? a, string? b) => a is not null && b is not null ? a + " · " + b : a ?? b ?? "";

    private static string Temp(double? v) => v is null ? "—°C" : string.Format(Loc.Culture, "{0:0}°C", v);

    private static string Pct(double? v)
    {
        if (v is null) return Loc.IsTurkish ? "%—" : "—%";
        return Loc.IsTurkish ? string.Format(Loc.Culture, "%{0:0}", v) : string.Format(Loc.Culture, "{0:0}%", v);
    }
}
