using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class AiProcessPriorityRetirement
{

    private static Outcome RunPhase(OwnedPriority? owned)
    {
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
}
