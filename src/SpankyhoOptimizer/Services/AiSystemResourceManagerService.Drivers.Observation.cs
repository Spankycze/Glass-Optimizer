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

    private bool TryDisableDriverAfterObservation(
        string name, ref AiSystemRuntimeItemState state, int start,
        AiSystemRuntimeConfig config, AdaptivePowerRuntimeStatus? candidatePowerStatus)
    {
        DateTime observationNow = DateTime.UtcNow;
        DateTime observed = AiDriverAutomationPolicy.ObservationStart(
            state.ObservationSinceUtc, state.DriverObservationLastUtc, observationNow);
        state = state with
        {
            ObservationSinceUtc = observed,
            DriverObservationLastUtc = observationNow,
            BlockedReason = string.Empty
        };
        _items[Key("driver", name)] = state;
        if (DateTime.UtcNow - observed < AiDriverAutomationPolicy.RequiredObservation(config.ObservationSeconds))
            return false;
        if (_maintenanceMutationCommitted)
            return false;

        // The long observation is only a preliminary candidate. Read
        // driver registry/device occupancy again at the write boundary;
        // never disable after a device arrives or Windows changes Start.
        DriverRegistrySnapshot latest = ReadDriverRegistrySnapshot(name);
        DateTime trialNow = DateTime.UtcNow;
        AiSystemSmoothnessHealth? freshHealth =
            AiSystemSmoothnessGuardService.ReadAgentSnapshot(trialNow);
        bool freshQuiet = AiMaintenanceBoundaryEvidencePolicy.CanStartNewTrial(
            candidatePowerStatus, trialNow,
            AiSystemSmoothnessGuardService.AllowsBackgroundExperiment(
                freshHealth, trialNow), _recoverInterruptedTrials);
        if (AiDriverAutomationPolicy.MutationBlockReason(
                latest.Installed, latest.WindowsOwned, latest.Type,
                latest.Start, latest.AttachedDevice, freshQuiet)
            is string mutationBlock)
        {
            SetBlocked("driver", name, "write boundary: " + mutationBlock);
            return false;
        }

        // Registry Enum Count alone cannot prove a demand-start
        // driver is inactive. Read the live Service Control Manager
        // driver state before journaling any next-boot disable.
        if (AiKernelDriverRuntimeProbe.BlockReason(name)
            is string liveDriverBlock)
        {
            SetBlocked("driver", name, "write boundary: " + liveDriverBlock);
            return false;
        }

        AiSystemRuntimeItemState intent = state with
        {
            Managed = true,
            Sleeping = true,
            OriginalServiceStart = start,
            PendingMutation = AiMaintenanceWriteAheadPolicy.DriverDisable,
            LastChangedUtc = DateTime.UtcNow
        };
        BeginWriteAheadMutation(state, intent);

        WriteServiceStartType(name, 4);
        int disabledDriverStart = ReadServiceStartType(name);
        if (AiMaintenanceWriteAheadPolicy.DriverDisableReadbackReason(
                disabledDriverStart) is string disableFailure)
            throw new InvalidOperationException(
                "AI driver disable readback: " + disableFailure);

        AiSystemRuntimeItemState completed = intent with
        {
            Managed = true,
            Sleeping = true,
            OriginalServiceStart = start,
            ObservationSinceUtc = null,
            DriverObservationLastUtc = null,
            CooldownUntilUtc = DateTime.UtcNow.AddSeconds(config.ActionCooldownSeconds),
            LastAction = "disabled for next boot after long idle observation",
            LastChangedUtc = DateTime.UtcNow,
            PerformanceVerified = false
        };
        CommitWriteAheadMutation(intent, completed);
        _maintenanceMutationCommitted = true;
        _lastAction = $"Driver {name}: optional demand-start driver disabled for next boot";
        AppendAction("driver", name, "disabled",
            $"long idle observation; no attached device; demand-start only; originalStart={start}; effect next boot");
        LogService.Info("ai-system",
            $"AI_SYSTEM_DRIVER_DISABLE name={name} originalStart={start} measuredPerformance=false nextBoot=true");
        return true;
    }
}
