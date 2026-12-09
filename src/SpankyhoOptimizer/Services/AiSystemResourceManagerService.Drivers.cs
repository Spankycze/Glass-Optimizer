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
    private void EvaluateSafeDrivers(
        AiSystemRuntimeConfig config, bool quietEnough,
        AdaptivePowerRuntimeStatus? candidatePowerStatus)
    {
        int driverStart = _driverCandidateCursor;
        _driverCandidateCursor = AiMaintenanceCandidatePolicy.NextCursor(
            driverStart, DriverAllowlist.Length);
        for (int offset = 0; offset < DriverAllowlist.Length; offset++)
        {
            int index = AiMaintenanceCandidatePolicy.IndexAt(
                driverStart, offset, DriverAllowlist.Length);
            string name = DriverAllowlist[index];
            if (!TryBeginDriverCandidate(name, index, quietEnough, out AiSystemRuntimeItemState state))
                continue;

            try
            {
                DriverRegistrySnapshot driver = ReadDriverRegistrySnapshot(name);
                int start = driver.Start;
                if (TryHandleDriverDisposition(name, state, start, driver, quietEnough))
                    continue;
                if (TryDisableDriverAfterObservation(
                        name, ref state, start, config, candidatePowerStatus))
                    return;
                continue;
            }
            catch (Exception ex)
            {
                if (AiMaintenanceWriteAheadPolicy.IsPending(GetState("driver", name)))
                    _recoverInterruptedTrials = true;
                SetBlocked("driver", name, ex.GetBaseException().Message);
            }
        }
    }

    // Legacy wall-clock helper is retained for existing diagnostic tests;
    // the live service dependency/ownership cache never calls this path.
}
