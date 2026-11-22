using System;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// User-invoked H02/H03 memory and GPU prerequisite check.
/// Configured RAM speed is evidence only; it cannot prove an XMP/EXPO profile
/// or Resizable BAR is enabled.
/// </summary>
internal static class FirmwareMemoryReadinessService
{
    internal sealed record Snapshot(string RamHardware, string Gpu);

    internal static async Task<Snapshot> InspectAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var overview = await SystemInfoService.GetSnapshotAsync().WaitAsync(token).ConfigureAwait(false);
        return new Snapshot(overview.RamHardware, overview.Gpu);
    }

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Nezjištěno" : value;

    internal static string Format(Snapshot snapshot)
    {
        return
            "RAM / XMP / EXPO\n" +
            "Aktuálně nakonfigurované parametry: " + Clean(snapshot.RamHardware) + "\n" +
            "XMP/EXPO profil: nezjištěno – Windows samotné neprokazují, " +
            "zda je profil aktivovaný.\n\n" +
            "GPU / Resizable BAR\n" +
            "Grafika: " + Clean(snapshot.Gpu) + "\n" +
            "ReBAR aktivní: nezjištěno – samotný model GPU neprokazuje, že funguje. " +
            "U NVIDIA ověř v NVIDIA Control Panel → System Information → Resizable BAR (Yes/No).\n\n" +
            "Jde pouze o čtení, bez změn nastavení, PCIe ani ovladačů.";
    }

    internal static string RunPolicySmoke()
    {
        string output = Format(new Snapshot("32 GB DDR4-3600", "RTX 3060 Ti"));
        if (!output.Contains("DDR4-3600", StringComparison.Ordinal) ||
            !output.Contains("RTX 3060 Ti", StringComparison.Ordinal) ||
            !output.Contains("XMP/EXPO profil: nezjištěno", StringComparison.Ordinal) ||
            !output.Contains("ReBAR aktivní: nezjištěno", StringComparison.Ordinal) ||
            output.Contains("ReBAR aktivní: ano", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Memory summary inferred an unsupported XMP/ReBAR state.");
        return "MEMORY_GPU_READONLY_POLICY_SMOKE_OK ramClock=true xmpUnknown=true rebarUnknown=true writes=0";
    }
}
