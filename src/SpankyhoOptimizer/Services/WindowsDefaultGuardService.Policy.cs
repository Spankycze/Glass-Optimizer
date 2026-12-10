using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{
    /// <summary>
    /// Isolated filesystem-only regression. Forces a real file-sharing collision,
    /// then concurrent appends. Never accesses the live repair journal or registry.
    /// Cleans up its own temporary folder in all cases.
    /// </summary>
    public static string RunJournalContentionSmoke()
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "SpankyGuardJournalSmoke-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "isolated.jsonl");
        Directory.CreateDirectory(directory);
        try
        {
            CheckJournalCollisionCases(path, directory);
            string consentPath = CheckJournalConcurrentApprovalCases(directory);
            CheckJournalLeaseCases(directory, consentPath);
            CheckJournalSevenApprovalsCases(directory);
            return "DEFAULT_GUARD_JOURNAL_CONTENTION_OK entries=9 collisions=protected consentWrites=8/8 invalidConsentPreserved=4 liveRegistryWrites=0";
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogService.Info("default-guard", "Temporary journal test cleanup skipped: " +
                    ex.GetType().Name);
            }
        }
    }


}
