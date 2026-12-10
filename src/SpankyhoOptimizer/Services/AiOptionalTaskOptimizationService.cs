using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

// Optional Windows maintenance/telemetry tasks are a separate automatic scope.
// Only the existing AI allowlist is eligible for writes; all installed tasks
// are observed by AiSystemInventoryCoverageService. Never touch update/security
// reconciliation or user/third-party tasks merely because they exist.
internal sealed partial class AiOptionalTaskOptimizationService
{
    private sealed record Ownership(bool Applied, bool Suppressed);
    private static readonly string JournalPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-optional-task-ownership.json");
    private readonly Dictionary<string, Ownership> _owned = new(StringComparer.OrdinalIgnoreCase);
    private long _lastStamp;
    private bool _loaded;
    private long _missingPreferenceSinceStamp;
    internal int ManagedCount => _owned.Count(x => x.Value.Applied && !x.Value.Suppressed);
    internal string LastError { get; private set; } = "";

    internal (bool KeepOwned, bool AllowNewWrites) ReadUserPreference()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\SpankyhoOptimizer\AI");
            object? preference = key?.GetValue("DisableOptionalBackgroundTasks");
            if (preference is int value)
            {
                // DWORD 0 is an immediate opt-out, not a transient absence.
                _missingPreferenceSinceStamp = 0;
                return (value == 1, value == 1);
            }
            // Missing value is temporarily tolerated ONLY for owned tasks.
            // Do not start any new mutations without explicit DWORD 1.
            if (preference is null && File.Exists(JournalPath))
            {
                long stamp = Stopwatch.GetTimestamp();
                if (_missingPreferenceSinceStamp == 0)
                    _missingPreferenceSinceStamp = stamp;
                bool grace = Stopwatch.GetElapsedTime(
                    _missingPreferenceSinceStamp, stamp) < TimeSpan.FromMinutes(2);
                return (grace, false);
            }
            _missingPreferenceSinceStamp = 0;
        }
        catch { _missingPreferenceSinceStamp = 0; }
        return (false, false);
    }

    internal string? Tick(bool enabled, IReadOnlyList<string> allowed, CancellationToken token)
    {
        try
        {
            var (setupHandled, states, utcNow) = TickOptionalTaskSetupPhase(enabled, allowed, token);
            if (setupHandled) return null;
            var (restoreHandled, restoreResult) = TickOptionalTaskRestorePhase(enabled, states, token);
            if (restoreHandled) return restoreResult;
            return TickOptionalTaskDisablePhase(allowed, states, utcNow, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LastError = ex.GetBaseException().Message;
            LogService.Error("ai-system", "Automatic optional task optimization failed", ex);
            return null;
        }
    }

    private void SaveJournal()
    {
        AtomicFileService.WriteAllBytesAtomic(JournalPath,
            JsonSerializer.SerializeToUtf8Bytes(_owned));
    }
}
