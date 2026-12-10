using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class AiProcessPriorityRetirement
{

    private static Outcome RestoreIfStillOwnedPhase(OwnedPriority owned, Process? process)
    {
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
}
