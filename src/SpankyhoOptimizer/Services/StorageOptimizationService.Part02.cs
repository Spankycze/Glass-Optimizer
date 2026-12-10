using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{
    private static async Task RestoreAttemptedChangesAsync(
        StorageOptimizationSnapshot before, bool trimAttempted,
        bool lastAccessAttempted, bool taskAttempted)
    {
        var plan = PlanRestore(before, trimAttempted, lastAccessAttempted, taskAttempted);
        if (plan.TrimDisableDeleteNotify is null &&
            plan.LastAccessMode is null && plan.ScheduledOptimize is null)
            return;

        using var rollbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await ExecuteRestorePlanAsync(
            plan,
            (enabled, token) => new TaskSchedulerService().SetEnabledAsync(ScheduledDefrag, enabled, token),
            (value, token) => RequireFsutilAsync($"behavior set disablelastaccess {value}", token),
            (value, token) => RequireFsutilAsync($"behavior set DisableDeleteNotify {value}", token),
            token => ReadAsync(token, forceRefresh: true),
            rollbackTimeout.Token).ConfigureAwait(false);
    }

    // Same production rollback logic receives mock delegates in offline tests:
    // no fsutil, TaskScheduler or registry modifications during the fixture.
    internal static async Task ExecuteRestorePlanAsync(
        StorageRestorePlan plan,
        Func<bool, CancellationToken, Task> restoreScheduled,
        Func<int, CancellationToken, Task> restoreLastAccess,
        Func<int, CancellationToken, Task> restoreTrim,
        Func<CancellationToken, Task<StorageOptimizationSnapshot>> readback,
        CancellationToken token)
    {
        // Continue independent restore attempts if one command fails; never
        // report success before an uncached read-back of attempted fields.
        var errors = new List<Exception>(4);
        async Task AttemptAsync(string label, Func<Task> restore)
        {
            try { await restore().ConfigureAwait(false); }
            catch (Exception ex)
            {
                errors.Add(new InvalidOperationException(label + " rollback selhal.", ex));
            }
        }

        if (plan.ScheduledOptimize is bool enabled)
            await AttemptAsync("Scheduled Optimize", () =>
                restoreScheduled(enabled, token)).ConfigureAwait(false);
        if (plan.LastAccessMode is int lastMode)
            await AttemptAsync("NTFS Last Access", () =>
                restoreLastAccess(lastMode, token)).ConfigureAwait(false);
        if (plan.TrimDisableDeleteNotify is int trimValue)
            await AttemptAsync("NTFS TRIM", () =>
                restoreTrim(trimValue, token)).ConfigureAwait(false);

        // Force a fresh readback, never a possibly stale two-second snapshot.
        try
        {
            var restored = await readback(token).ConfigureAwait(false);
            if (plan.ScheduledOptimize.HasValue &&
                restored.ScheduledOptimizeEnabled != plan.ScheduledOptimize)
                errors.Add(new InvalidOperationException("Scheduled Optimize rollback read-back mismatch."));
            if (plan.LastAccessMode.HasValue && restored.LastAccessMode != plan.LastAccessMode)
                errors.Add(new InvalidOperationException("Last Access rollback read-back mismatch."));
            if (plan.TrimDisableDeleteNotify.HasValue &&
                restored.TrimEnabled != (plan.TrimDisableDeleteNotify.Value == 0))
                errors.Add(new InvalidOperationException("TRIM rollback read-back mismatch."));
        }
        catch (Exception ex)
        {
            errors.Add(new InvalidOperationException("Storage rollback read-back failed.", ex));
        }

        if (errors.Count != 0)
            throw new AggregateException("Původní stav úložiště nebyl plně obnoven a ověřen.", errors);
    }

    // Fault injection into the actual production rollback executor: all
    // operations below are delegates in memory, no storage settings touched.
    internal static async Task<string> RunRollbackFaultInjectionSmokeAsync()
    {
        var original = new StorageOptimizationSnapshot(false, 2, "", null, "", false, "");
        var plan = PlanRestore(original, true, true, true);
        var invoked = new List<string>();
        Task RestoreTask(bool value, CancellationToken _) {
            invoked.Add("task:" + value);
            return Task.CompletedTask;
        }
        Task RestoreLast(int value, CancellationToken _) {
            invoked.Add("last:" + value);
            return Task.CompletedTask;
        }
        Task RestoreTrim(int value, CancellationToken _) {
            invoked.Add("trim:" + value);
            return Task.CompletedTask;
        }
        Task<StorageOptimizationSnapshot> Read(CancellationToken _) {
            invoked.Add("read");
            return Task.FromResult(original);
        }
        static void Verify(List<string> actual, string expected)
        {
            if (string.Join(",", actual) != expected)
                throw new InvalidOperationException("Rollback fault-injection order mismatch: " +
                    string.Join(",", actual));
        }

        await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
            Read, CancellationToken.None).ConfigureAwait(false);
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        async Task FailedTask(bool value, CancellationToken ct) {
            await RestoreTask(value, ct).ConfigureAwait(false);
            throw new InvalidOperationException("Injected task write failure.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, FailedTask, RestoreLast, RestoreTrim,
                Read, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected task write failure went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("Scheduled Optimize", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        Task<StorageOptimizationSnapshot> WrongRead(CancellationToken _) {
            invoked.Add("read");
            return Task.FromResult(original with { LastAccessMode = 3 });
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
                WrongRead, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected readback mismatch went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("Last Access", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        Task<StorageOptimizationSnapshot> FailedRead(CancellationToken _) {
            invoked.Add("read");
            throw new InvalidOperationException("Injected readback unavailable.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
                FailedRead, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected readback failure went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("read-back", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        async Task CancelledTask(bool value, CancellationToken ct) {
            await RestoreTask(value, ct).ConfigureAwait(false);
            throw new OperationCanceledException("Injected cancelled task operation.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, CancelledTask, RestoreLast, RestoreTrim,
                Read, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected cancellation went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].InnerException is OperationCanceledException) { }
        Verify(invoked, "task:False,last:2,trim:1,read");
        return "STORAGE_ROLLBACK_FAULT_INJECTION_OK cases=5 commands=mocked readback=mocked";
    }

    private static async Task<bool?> ReadScheduledOptimizeAsync(CancellationToken token)
    {
        try
        {
            return await Task.Run(
                () => TaskSchedulerComService.GetEnabled(ScheduledDefrag, token),
                token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Page navigation cancellation is not a failed disk read. Keep
            // it cancelled so ReadAsync cannot publish an incomplete snapshot.
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error("storage", "Scheduled Optimize read-back failed", ex);
            return null;
        }
    }

    internal static async Task<string> RunScheduledOptimizeCancellationSmokeAsync()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        try { await ReadScheduledOptimizeAsync(cts.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return "STORAGE_CANCEL_SMOKE_OK";
        }
        throw new InvalidOperationException("Storage cancellation did not propagate.");
    }

    private static async Task RequireFsutilAsync(string args, CancellationToken token)
    {
        var result = await ProcessRunner.RunAsync(
            "fsutil.exe", args, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException((result.StdErr + Environment.NewLine + result.StdOut).Trim());
    }

    private static bool? ParseTrimEnabled(string text)
    {
        // NTFS is the reliable default for local Windows SSD volumes.
        // ReFS can have different defaults by version; don't confuse an enabled
        // ReFS line with NTFS being disabled (or vice versa).
        // The native rule reads the digit out of the same line and abstains on a
        // text whose case or digit classes the two engines could read
        // differently; a line it finds no capture on is no answer here either.
        if (RustNativeCore.TryReadTrimNotifyDigit(text, out string digit))
            return digit.Length == 0 ? null : digit == "0";
        var match = NtfsTrimNotifyRegex().Match(text);
        return match.Success ? match.Groups["digit"].Value == "0" : null;
    }

    internal static string RunTrimParserSmoke()
    {
        if (ParseTrimEnabled("NTFS DisableDeleteNotify = 0\r\nReFS DisableDeleteNotify = 1") != true ||
            ParseTrimEnabled("NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0") != false ||
            ParseTrimEnabled("ReFS DisableDeleteNotify = 0") != null)
            throw new InvalidOperationException("NTFS TRIM filesystem parsing regression.");
        if (RecommendedLastAccessMode(0) != 1 ||
            RecommendedLastAccessMode(2) != 3 ||
            RecommendedLastAccessMode(1) != null ||
            RecommendedLastAccessMode(3) != null ||
            RecommendedLastAccessMode(4) != null ||
            RecommendedLastAccessMode(null) != null)
            throw new InvalidOperationException("NTFS Last Access mode preservation regression.");

        // The query prints three sentences that look like an answer and one that
        // is one. Where the policy disables 8.3 names on all volumes the volume
        // line still reads 0, so only the resolved sentence may reach the page,
        // and the two parentheticals must not be able to feed it.
        const string eightDisabled =
            "The volume state is: 0 (8dot3 name creation is ENABLED)\r\n" +
            "The registry state is: 1 (8dot3 name creation is DISABLED on all volumes)\r\n" +
            "\r\n" +
            "Based on the above settings, 8dot3 name creation is DISABLED on \"C:\"\r\n";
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

    // The native rules answer with the digit run the managed group held, so this
    // side parses it either way and an oversized or unknown number stays unknown
    // on both paths.
    private static int? ParseFirstInt(string text, string pattern, TextCapture? native = null)
    {
        if (native is not null && native(text, out string digits))
            return digits.Length != 0 && int.TryParse(digits, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
        var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
        return match.Success && int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value) ? value : null;
    }

    // `fsutil 8dot3name query` weighs the system policy against the per-volume
    // setting and prints its own conclusion. The digits it names before that are
    // not the answer on their own: with the policy at 1 the volume still reads 0
    // while creation is disabled, and the two numbers do not even share a value
    // space. Only the resolved sentence is quoted here, and it is anchored on
    // its own prefix because the phrase `8dot3 name creation is` appears in the
    // two parentheticals as well, where it describes a setting and not the
    // outcome.
    private static string? ParseEightDotThreeVerdict(string text)
    {
        var match = EightDotThreeVerdictRegex().Match(text);
        return match.Success ? match.Groups["state"].Value.ToUpperInvariant() : null;
    }

    // A real, reversible Storage Recommended tweak: preserve the original
    // Windows-managed vs user-managed policy mode when disabling Last Access.
    // 0/1 are user-managed; 2/3 are system-managed. Never overwrite unknowns.
    internal static int? RecommendedLastAccessMode(int? mode) => mode switch
    {
        0 => 1,
        2 => 3,
        _ => null
    };

    private static string FormatLastAccess(int? mode) => mode switch
    {
        0 => "Enabled (user managed)",
        1 => "Disabled (user managed)",
        2 => "Enabled (system managed)",
        3 => "Disabled (system managed)",
        _ => "Nezjištěno"
    };

    private static string FormatEightDotThree(string? verdict) => verdict switch
    {
        "ENABLED" => "Enabled on this volume",
        "DISABLED" => "Disabled on this volume",
        _ => "Nezjištěno"
    };
}
