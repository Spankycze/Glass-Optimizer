using System;

namespace SpankyhoOptimizer.Services;

public enum TaskSafetyLevel { Safe, Conditional, Critical }
public sealed record TaskSafetyInfo(TaskSafetyLevel Level, string Reason);

public static class TaskSafetyService
{
    public static TaskSafetyInfo Classify(string path)
    {
        // The core answers the tier from its own copy of the two prefix tables;
        // a text it will not commit to leaves the chain below untouched, and the
        // reason a tier is described by stays here so both paths say the same.
        if (RustNativeCore.TryReadTaskPathSafetyLevel(path, out int level) &&
            level is >= 0 and <= 2)
            return Info((TaskSafetyLevel)level);

        string p = path ?? string.Empty;
        if (p.StartsWith("\\Microsoft\\Windows\\TaskScheduler\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Servicing\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\WindowsUpdate\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\UpdateOrchestrator\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\WaaSMedic\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Registry\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\RecoveryEnvironment\\", StringComparison.OrdinalIgnoreCase))
            return Info(TaskSafetyLevel.Critical);

        if (p.StartsWith("\\Microsoft\\Windows\\Defrag\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\DiskCleanup\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Maintenance\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Diagnosis\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\DiskDiagnostic\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows Defender\\", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("\\Microsoft\\Windows\\Windows Error Reporting\\", StringComparison.OrdinalIgnoreCase))
            return Info(TaskSafetyLevel.Conditional);

        return Info(TaskSafetyLevel.Safe);
    }

    private static TaskSafetyInfo Info(TaskSafetyLevel level) => level switch
    {
        TaskSafetyLevel.Critical => new(level,
            "Systémová úloha důležitá pro Task Scheduler, servicing nebo Windows Update."),
        TaskSafetyLevel.Conditional => new(level,
            "Systémová údržba; vypínej jen pokud víš, že ji nahrazuješ jiným mechanismem."),
        _ => new(level, "Úloha není na interním seznamu kritických Windows tasků."),
    };

    public static bool CanDisable(string path) => Classify(path).Level != TaskSafetyLevel.Critical;
}
