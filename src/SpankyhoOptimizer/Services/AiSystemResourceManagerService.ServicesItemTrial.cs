using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private int StartServiceTrial(AdaptivePowerRuntimeStatus? candidatePowerStatus, AiSystemRuntimeConfig config, string name, AiSystemRuntimeItemState state, ServiceControllerStatus status, ServiceController controller, double baselineLoad)
    {
        // The 30-second dependent-service cache is useful for
        // observation, but never authoritative at mutation time.
        // Re-evaluate live service state and dependencies immediately
        // before stopping it for the initial measured experiment.
        if (TryGetServiceReapplyBlockReason(name) is string freshServiceBlock)
        {
            SetBlocked("service", name,
                "revalidated before AI trial: " + freshServiceBlock);
            return 2;
        }

        int originalStart = ReadServiceStartType(name);
        if (AiMaintenanceServiceStartPolicy.BlockReason(originalStart, null)
            is string unsupportedStart)
        {
            SetBlocked("service", name, unsupportedStart);
            return 2;
        }
        bool wasRunning = status == ServiceControllerStatus.Running;
        // The existing smoothness sampler measured this before any
        // service mutation; an absent snapshot stays inconclusive.
        // A service can become unsafe while the synchronous live
        // dependency/readback checks are running. Recheck at the
        // WRITE boundary, using current-process evidence only.
        DateTime trialNow = DateTime.UtcNow;
        AiSystemSmoothnessHealth? trialSnapshot =
            AiSystemSmoothnessGuardService.ReadAgentSnapshot(trialNow);
        if (!AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(
                candidatePowerStatus, trialNow,
                AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(
                    trialSnapshot, trialNow), _recoverInterruptedTrials))
        {
            SetBlocked("service", name,
                "fresh AI CPU/RAM/disk quiet evidence lost before service mutation");
            return 2;
        }
        double? baselineAvailableRam = AiPassiveMemoryTrialPolicy.FreshAvailableMiB(
            trialSnapshot, trialNow, null, null);
        // Revalidate recently confirmed device usage at the write
        // boundary; the original candidate scan is not admission proof.
        if (AiOptionalServiceDemandPolicy.HasRecentDemand(
                GetState("service", name), trialNow))
        {
            SetBlocked("service", name,
                "new device-use evidence before service write; trial cancelled");
            return 2;
        }

        // The device/workload gate is conservative, and the live
        // service start/dependency state can change while telemetry
        // is read. Revalidate original ownership immediately before
        // journaling and stopping a service.
        if (TryGetServiceReapplyBlockReason(name, originalStart)
            is string finalServiceBlock)
        {
            SetBlocked("service", name,
                "final service trial gate: " + finalServiceBlock);
            return 2;
        }

        // Journal the original state BEFORE the first OS write. A
        // crash after Stop but before normal persistence is recoverable.
        AiSystemRuntimeItemState intent = state with
        {
            Managed = true,
            Sleeping = true,
            OriginalServiceStart = originalStart,
            WasRunningBefore = wasRunning,
            VerificationStartedUtc = DateTime.UtcNow,
            VerificationPhase = "CandidateB",
            PerformanceVerified = false,
            PendingMutation = AiMaintenanceWriteAheadPolicy.ServiceStop
        };
        BeginWriteAheadMutation(state, intent);

        controller.Stop();
        controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
        if (controller.Status != ServiceControllerStatus.Stopped)
            throw new InvalidOperationException($"{name} nepotvrdila Stop.");

        if (originalStart == 2)
            WriteServiceStartType(name, 3);

        // The initial candidate may look stopped while Windows
        // refused the Auto->Demand setting. Never commit a trial
        // unless BOTH SCM status and live Start are confirmed.
        controller.Refresh();
        int candidateStart = ReadServiceStartType(name);
        if (AiMaintenanceRevalidationPolicy.ServiceCandidateReadbackReason(
                originalStart, candidateStart, controller.Status)
            is string candidateFailure)
            throw new InvalidOperationException(
                "initial Candidate B service readback: " + candidateFailure);

        AiSystemRuntimeItemState completed = MarkTrialStarted(
            intent with
            {
                Managed = true,
                Sleeping = true,
                OriginalServiceStart = originalStart,
                WasRunningBefore = wasRunning
            },
            config.ActionCooldownSeconds, baselineLoad, baselineAvailableRam);
        CommitWriteAheadMutation(intent, completed);
        _quietLoadSamples.Clear();
        _maintenanceMutationCommitted = true;
        _lastAction = $"Service {name}: measured background-pressure trial";
        AppendAction("service", name, "stopped", $"measured background pressure; originalStart={originalStart}");
        LogService.Info("ai-system", $"AI_SYSTEM_SERVICE_SLEEP name={name} originalStart={originalStart} measuredPressure=true");
        return 3;
    }
}

