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

    private bool TryBeginDriverCandidate(
        string name, int index, bool quietEnough,
        out AiSystemRuntimeItemState state)
    {
        state = default!;
        // A driver absent from the current Services registry is not a
        // valid NEW experiment. Keep any old owned/pending journal item
        // on its original recovery path instead of deleting history.
        if (!WindowsComponentCatalogPolicy.DriverRegistered(name) &&
            (!_items.TryGetValue(DriverAllowlistKeys[index], out var tracked) ||
             (!tracked.Managed && !tracked.Sleeping &&
              string.IsNullOrEmpty(tracked.PendingMutation))))
            return false;
        if (!quietEnough)
        {
            // No durable owner/observation: don't fill the journal
            // with dummy driver rows while user activity forbids trials.
            if (!_items.TryGetValue(DriverAllowlistKeys[index], out state))
                return false;
        }
        else
            state = GetState("driver", name);
        if (AiMaintenanceWriteAheadPolicy.IsUnownedPending(state))
        {
            _recoverInterruptedTrials = true;
            SetBlocked("driver", name,
                "pending journal without confirmed AI ownership; no Windows write");
            return false;
        }
        if (AiMaintenanceCandidatePolicy.ShouldDeferForCooldown(state, DateTime.UtcNow))
            return false;
        if (!state.Managed && state.Rollbacks >= 2)
        {
            SetBlocked("driver", name, "AI learned protection • opakovaně obnoveno systémem");
            return false;
        }

        // During foreground work the AI can neither start nor continue
        // unowned driver-disabling observations. Avoid a native registry
        // + Enum probe for every unowned candidate. Managed drivers still
        // ALWAYS reach the live readback/restore branches below.
        if (!AiMaintenanceSchedulingPolicy.NeedsDriverRegistryRead(
                quietEnough, state.Managed, state.Sleeping,
                !string.IsNullOrEmpty(state.PendingMutation)))
        {
            AiSystemRuntimeItemState suspended =
                AiMaintenanceSchedulingPolicy.SuspendUnownedDriverObservation(state);
            if (!ReferenceEquals(state, suspended))
                _items[Key("driver", name)] = suspended;
            return false;
        }
        return true;
    }
}
