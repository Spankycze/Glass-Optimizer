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
    private async Task<bool> UpdateServiceFeedbackAsync(
        Owner owner, AiSystemSmoothnessHealth? telemetry,
        DateTime now, bool comparableIdle, CancellationToken token)
    {
        if (owner.Kind != "service" || owner.Pending) return false;
        string key = Key(owner.Kind, owner.Id);
        bool hasRecentVerdict = _feedback.TryGetValue(key, out var previous) &&
            previous!.UpdatedUtc >= owner.AppliedUtc;
        if (hasRecentVerdict)
            return previous!.Verdict is "no-observed-gain" or "inconclusive";
        if (MissingCompletedVerdict(owner.FeedbackSamples, hasRecentVerdict))
        {
            // A journal repair can intentionally quarantine an invalid
            // auxiliary verdict while preserving the already collected
            // three durable B samples. Do NOT add a fourth sample and then
            // fail the entire owner journal on the next leased read.
            _feedback[key] = new FeedbackOutcome(now, "inconclusive",
                owner.FeedbackSamples, AppKey: owner.AppKey);
            await PersistAsync(token).ConfigureAwait(false);
            return true; // Recover the previously stopped helper safely.
        }

        // A startup Run entry only saves next-logon work. By contrast the
        // Steam helper actually stops now, so ONLY the service receives a
        // live CPU/available-RAM trend estimate, using the existing cached
        // FanAgent telemetry (no extra hardware polling/process spawning).
        return await UpdateServiceFeedbackAsyncPhase(owner, telemetry, now, comparableIdle, token, key);
    }

    // Decisions begin with the tick's quiet CPU/game/disk evidence, but
    // asynchronous native inventories and write-ahead persistence can delay
    // the actual mutation. Revalidate BOTH the selected automation scope and
    // the latest in-process quiet evidence at the final native write boundary.
    // Recovery/restoration never calls this gate; it must still work on AI-off.
    internal static bool MayMakeNewIdleNativeWrite(
        AiSystemRuntimeConfig current, string kind, bool quietEvidence)
    {
        bool scopeEnabled = kind switch
        {
            "startup" => true,
            "service" => current.ServicesEnabled,
            "task" => current.ScheduledTasksEnabled,
            _ => false
        };
        return current.Enabled && current.SelfOptimizationEnabled &&
            scopeEnabled && quietEvidence;
    }

    private static void RequireLiveAiWriteScope(string kind)
    {
        AiSystemRuntimeConfig current = AiSystemResourceManagerService.LoadConfig();
        // The cached FanAgent measurement and recovery cooldown are checked
        // afresh, not the tick's old canOptimizeNow boolean. Missing or stale
        // measurements fail closed without extra process/hardware polling.
        bool quietEvidence = AiSystemSmoothnessGuardService.AllowsBackgroundExperiment();
        if (!MayMakeNewIdleNativeWrite(current, kind, quietEvidence))
            throw new PrewriteAdmissionException(
                "AI scope or fresh CPU/game/disk quiet evidence lost before native write");
    }

    private async Task<bool> ApplyAsync(Owner owner, Func<Task> apply, CancellationToken token)
    {
        string key = Key(owner.Kind, owner.Id);
        _owned[key] = owner; // Durable ownership BEFORE the first Windows write.
        await PersistAsync(token).ConfigureAwait(false);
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

    // The tick's startup inventory is captured BEFORE awaited process and
    // telemetry reads. A user may re-enable an AI-owned HKCU Run entry in the
    // meantime; consulting only that old snapshot would keep it 'owned'
    // indefinitely. Query fresh native state before deciding whether
    // to keep the hold, not just later inside RestoreAsync. An unreadable
    // startup snapshot must abort this tick and retry instead of being
    // silently misclassified as an idle resource.
    private static async Task<bool> HasFreshEnabledOwnedStartupAsync(
        Owner owner,
        Func<CancellationToken, Task<IReadOnlyList<StartupEntry>>> read,
        CancellationToken token)
    {
        IReadOnlyList<StartupEntry> current = await read(token).ConfigureAwait(false);
        // A user can re-enable the SAME registry value and simultaneously
        // edit its command. That still ends our right to hold the startup
        // disabled: detect an occupied Run SLOT, not only byte-identical
        // owner commands. RestoreAsync will separately reject any ambiguous
        // or repointed target without modifying external registry values.
        return HasOwnedStartupSlot(owner, current, enabled: true);
    }

    private static async Task<bool> WasExternallyRestoredAsync(
        Owner owner, CancellationToken token)
    {
        if (owner.Kind == "startup")
            return await HasFreshEnabledOwnedStartupAsync(
                owner, StartupManagerService.GetAiUserRunAsync, token)
                .ConfigureAwait(false);
        if (owner.Kind == "service")
        {
            using var service = new ServiceController(owner.Id);
            return service.Status == ServiceControllerStatus.Running;
        }
        if (owner.Kind == "task")
            return TaskSchedulerComService.GetRuntimeState(owner.Id, token).Enabled;
        return false;
    }
}