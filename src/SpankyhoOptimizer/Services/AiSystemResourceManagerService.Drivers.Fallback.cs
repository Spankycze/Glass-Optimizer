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

    private bool HandleDriverFallbackChain(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver, bool quietEnough)
    {
        if (HandleDriverFallbackGuardsPhase(name, state, start, driver)) return true;
        if (HandleDriverFallbackAttachedPhase(name, state, start, driver)) return true;
        return HandleDriverFallbackQuietPhase(name, state, start, driver, quietEnough);
    }
}
