using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{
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
        await ExecuteRestorePlanAsyncPhase(plan, restoreScheduled, restoreLastAccess, restoreTrim, readback, token);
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
        return RunTrimParserSmokePhase(eightDisabled);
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
