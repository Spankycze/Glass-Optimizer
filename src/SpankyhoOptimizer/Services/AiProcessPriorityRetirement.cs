using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Retirement cleanup for the removed automatic process-priority feature.
/// Earlier versions could lower one allowlisted background process to
/// BelowNormal and recorded that ownership in
/// "ai-process-priority-ownership.json". No new ownership can be taken
/// because the scheduling code is gone, so the only remaining job is to give
/// back what an older version still owns. Ownership is re-verified by
/// PID + start time + trusted executable path before any priority write; a
/// record that cannot be read or checked stays on disk for the next start.
/// </summary>
internal static class AiProcessPriorityRetirement
{
    private static readonly string JournalPath =
        Path.Combine(LogService.Root, "ai-process-priority-ownership.json");
    private static readonly string FeedbackPath =
        Path.Combine(LogService.Root, "ai-process-priority-last-trial.json");

    private sealed record OwnedPriority(int Pid, long StartUtcTicks, string? Name, string? ImagePath);

    private enum Outcome
    {
        NothingOwned,
        Restored,
        OwnershipGone,
        RetryLater
    }

    private static int _drained;

    internal static void DrainOnce()
    {
        if (Interlocked.CompareExchange(ref _drained, 1, 0) != 0) return;
        if (Run() == Outcome.RetryLater) _drained = 0;
    }

    internal static string RunFunctionalSmoke()
    {
        Outcome missing = Run();
        if (missing is not (Outcome.NothingOwned or Outcome.RetryLater))
            throw new InvalidOperationException("Priority retirement touched an absent journal.");
        return $"AI_PROCESS_PRIORITY_RETIREMENT_SMOKE_OK absentJournal={missing} priorityWrites=0";
    }

    private static Outcome Run()
    {
        OwnedPriority? owned;
        try
        {
            owned = JsonSerializer.Deserialize<OwnedPriority>(File.ReadAllText(JournalPath));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            DeleteFeedbackIfPresent();
            return Outcome.NothingOwned;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or ArgumentException)
        {
            LogService.Error("ai-system",
                "AI process priority ownership journal is unreadable; keeping it", ex);
            return Outcome.RetryLater;
        }

        if (owned is null)
        {
            DeleteFeedbackIfPresent();
            return Outcome.NothingOwned;
        }
        if (owned.Pid <= 0 || owned.StartUtcTicks <= 0 ||
            !TrustedExecutable(owned.Name, owned.ImagePath))
        {
            LogService.Error("ai-system",
                "AI process priority ownership journal is untrusted; keeping it");
            return Outcome.RetryLater;
        }

        Outcome outcome = RestoreIfStillOwned(owned);
        if (outcome is Outcome.Restored or Outcome.OwnershipGone)
        {
            try
            {
                File.Delete(JournalPath);
                DeleteFeedbackIfPresent();
                LogService.Info("ai-system",
                    $"AI_PROCESS_PRIORITY_RETIRE pid={owned.Pid} name={owned.Name} outcome={outcome}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogService.Error("ai-system",
                    "AI process priority ownership journal could not be removed", ex);
                return Outcome.RetryLater;
            }
        }
        return outcome;
    }

    private static Outcome RestoreIfStillOwned(OwnedPriority owned)
    {
        Process? process = null;
        try
        {
            try
            {
                process = Process.GetProcessById(owned.Pid);
            }
            catch (ArgumentException)
            {
                // Exited or PID recycled: our BelowNormal change is already gone.
                return Outcome.OwnershipGone;
            }

            if (process.HasExited) return Outcome.OwnershipGone;
            if (process.StartTime.ToUniversalTime().Ticks != owned.StartUtcTicks)
                return Outcome.OwnershipGone;
            if (!string.Equals(process.MainModule?.FileName, owned.ImagePath,
                    StringComparison.OrdinalIgnoreCase))
                return Outcome.OwnershipGone;

            if (process.PriorityClass != ProcessPriorityClass.BelowNormal)
            {
                // The user or the program itself owns the current value.
                return Outcome.OwnershipGone;
            }

            process.PriorityClass = ProcessPriorityClass.Normal;
            process.Refresh();
            return process.PriorityClass == ProcessPriorityClass.Normal
                ? Outcome.Restored
                : Outcome.RetryLater;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or
            UnauthorizedAccessException or NotSupportedException)
        {
            LogService.Error("ai-system",
                "AI process priority ownership could not be verified; keeping the journal", ex);
            return Outcome.RetryLater;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static void DeleteFeedbackIfPresent()
    {
        try
        {
            if (File.Exists(FeedbackPath)) File.Delete(FeedbackPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Error("ai-system",
                "Retired priority trial feedback could not be removed", ex);
        }
    }

    private static bool TrustedExecutable(string? name, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
            return false;
        return RustNativeCore.AutomaticPriorityTrustedPath(name, Path.GetFullPath(path),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }
}
