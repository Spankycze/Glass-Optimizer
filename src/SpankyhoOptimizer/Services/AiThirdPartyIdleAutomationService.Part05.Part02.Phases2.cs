using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private async Task<bool> ApplyAsyncPhase(Owner owner, Func<Task> apply, CancellationToken token, string key)
    {
        try
        {
            await apply().ConfigureAwait(false);
            _owned[key] = owner with { Pending = false };
            if (owner.Kind == "startup")
                _feedback[key] = new FeedbackOutcome(DateTime.UtcNow,
                    "deferred-until-next-startup", 0, AppKey: owner.AppKey);
            else if (owner.Kind == "task")
                _feedback[key] = new FeedbackOutcome(DateTime.UtcNow,
                    "deferred-until-task-trigger", 0, AppKey: owner.AppKey);
            await PersistAsync(token).ConfigureAwait(false);
            LogService.Info("ai-system",
                $"AI_APP_IDLE_APPLIED kind={owner.Kind} app={owner.AppKey} id={owner.Id}");
            return true;
        }
        catch (PrewriteAdmissionException ex)
        {
            // Admission failed BEFORE the first native mutation. Keeping the
            // write-ahead owner here would let a later restore override an
            // entry the user disabled independently in the meantime.
            _owned.Remove(key);
            try
            {
                // Recovery cleanup is important even if a runtime tick was
                // cancelled after the original journal was committed.
                await PersistAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch
            {
                _owned[key] = owner; // Journal still contains pending owner.
                throw;
            }
            LogService.Info("ai-system",
                $"AI_APP_IDLE_PREWRITE_ABORT kind={owner.Kind} app={owner.AppKey} " +
                $"reason={ex.Message} pendingOwnerCleared=true windowsWrites=0");
            return false;
        }
        catch
        {
            // A Windows write may have partially succeeded. Keep durable
            // ownership for safe recovery rather than assuming no mutation.
            throw;
        }
    }
}
