using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{

    internal static string RunTrimParserSmokePhase(string eightDisabled)
    {
        if (ParseEightDotThreeVerdict(eightDisabled) != "DISABLED" ||
            FormatEightDotThree("DISABLED") != "Disabled on this volume" ||
            FormatEightDotThree("ENABLED") != "Enabled on this volume")
            throw new InvalidOperationException("NTFS 8.3 verdict did not survive the policy line.");
        string withoutVerdict = eightDisabled[..eightDisabled.IndexOf("Based", StringComparison.Ordinal)];
        if (ParseEightDotThreeVerdict(withoutVerdict) is not null ||
            ParseEightDotThreeVerdict("fsutil.exe : Volá\u010Dn\u00ED selhalo\r\nError 5") is not null)
            throw new InvalidOperationException("NTFS 8.3 verdict failed open on a text that has none.");

        var original = new StorageOptimizationSnapshot(false, 2, "", null, "", false, "");
        var restore = PlanRestore(original, true, true, true);
        if (restore.TrimDisableDeleteNotify != 1 || restore.LastAccessMode != 2 ||
            restore.ScheduledOptimize != false)
            throw new InvalidOperationException("Storage rollback original-values regression.");
        restore = PlanRestore(original, true, false, false);
        if (restore.TrimDisableDeleteNotify != 1 || restore.LastAccessMode != null ||
            restore.ScheduledOptimize != null)
            throw new InvalidOperationException("Storage rollback attempted-only regression.");
        restore = PlanRestore(original with { TrimEnabled = true, LastAccessMode = 0,
            ScheduledOptimizeEnabled = true }, true, true, true);
        if (restore.TrimDisableDeleteNotify != 0 || restore.LastAccessMode != 0 ||
            restore.ScheduledOptimize != true)
            throw new InvalidOperationException("Storage rollback inverse-original regression.");
        restore = PlanRestore(original with { TrimEnabled = null, LastAccessMode = null,
            ScheduledOptimizeEnabled = null }, true, true, true);
        if (restore.TrimDisableDeleteNotify != null || restore.LastAccessMode != null ||
            restore.ScheduledOptimize != null)
            throw new InvalidOperationException("Storage rollback unknown-values regression.");
        return "SSD_TRIM_PARSER_SMOKE_OK ntfs=independent refs=ignored lastaccess=ownership-preserved " +
            "eight=verdict-only rollback=attempted-only";
    }
}
