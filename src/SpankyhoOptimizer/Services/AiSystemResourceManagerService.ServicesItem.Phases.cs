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

    private (int Flow, ServiceControllerStatus Status, bool StatusRunning) EvaluateServicePreGatePhase(bool quietEnough, IReadOnlyDictionary<string, ServiceControllerStatus> serviceStates, HashSet<string> unreadableServices, string name, AiSystemRuntimeItemState state)
    {
        if (!serviceStates.TryGetValue(name, out ServiceControllerStatus status))
        {
            // Missing in a COMPLETE SCM enumeration != a known
            // installed service whose status could not be read.
            SetBlocked("service", name, unreadableServices.Contains(name)
                ? "service status unreadable" : "not installed");
            return (2, default, default);
        }

        bool statusRunning = status == ServiceControllerStatus.Running;
        bool windowsOwned = !(!state.Managed && (!statusRunning || !quietEnough)) && IsWindowsOwnedServiceEntry(name);
        if (RustNativeCore.TryEvaluateServicePreControllerGate(
                state.Managed, state.Sleeping, statusRunning, quietEnough, windowsOwned, out int preGate))
        {
            if (preGate == RustNativeCore.SvcPreResetObservation)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (preGate == RustNativeCore.SvcPreBlockUntrustedOwned)
            {
                SetBlocked("service", name, "cesta spravované služby se změnila; ruční obnova nutná, AI záznam zachován");
                return (2, default, default);
            }
            if (preGate == RustNativeCore.SvcPreBlockUntrustedUnowned)
            {
                SetBlocked("service", name, "není potvrzená Windows/System32 komponenta");
                return (2, default, default);
            }
        }
        else
        {
            if (!state.Managed && status != ServiceControllerStatus.Running)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (!state.Managed && !quietEnough)
            {
                ResetObservation("service", name);
                return (2, default, default);
            }
            if (!windowsOwned)
            {
                SetBlocked("service", name, state.Managed && state.Sleeping
                    ? "cesta spravované služby se změnila; ruční obnova nutná, AI záznam zachován"
                    : "není potvrzená Windows/System32 komponenta");
                return (2, default, default);
            }
        }
        return (0, status, statusRunning);
    }
}

