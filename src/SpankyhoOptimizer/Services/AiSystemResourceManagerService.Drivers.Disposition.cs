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

    private static RustNativeCore.AiDriverDispositionInputNative BuildDriverDispositionInput(
        AiSystemRuntimeItemState state, DriverRegistrySnapshot driver,
        int start, bool quietEnough)
    {
        return new RustNativeCore.AiDriverDispositionInputNative
        {
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            Installed = (byte)(driver.Installed ? 1 : 0),
            WindowsOwned = (byte)(driver.WindowsOwned ? 1 : 0),
            TypeEligible = (byte)(AiDriverAutomationPolicy.IsEligibleDriverType(driver.Type) ? 1 : 0),
            AttachedDevice = (byte)(driver.AttachedDevice ? 1 : 0),
            ShouldReleaseHold = (byte)(state.Managed && state.Sleeping && start == 4 && !driver.AttachedDevice && AiDriverAutomationPolicy.ShouldRelease(state, DateTime.UtcNow) ? 1 : 0),
            OriginalIsDemand = (byte)(state.OriginalServiceStart is int origStart && origStart == 3 ? 1 : 0),
            CanRestoreAttached = (byte)(state.Managed && state.Sleeping && start == 4 && driver.AttachedDevice && AiDriverAutomationPolicy.CanRestoreAttachedDevice(state, start, true) ? 1 : 0),
            QuietEnough = (byte)(quietEnough ? 1 : 0),
            StartTypeEligible = (byte)(AiDriverAutomationPolicy.IsEligibleStartType(start) ? 1 : 0),
            StartType = start
        };
    }

    private bool TryHandleDriverDisposition(
        string name, AiSystemRuntimeItemState state, int start,
        DriverRegistrySnapshot driver, bool quietEnough)
    {
        RustNativeCore.AiDriverDispositionInputNative dispInput =
            BuildDriverDispositionInput(state, driver, start, quietEnough);
        if (!RustNativeCore.TryClassifyDriverDisposition(in dispInput, out int disposition))
            return HandleDriverFallbackChain(name, state, start, driver, quietEnough);
        if (HandleDriverBlockCasesPhase(disposition, name, state, start, driver, quietEnough)) return true;
        if (HandleDriverRestoreHoldPhase(disposition, name, state, start, driver, quietEnough)) return true;
        if (HandleDriverAttachedPhase(disposition, name, state, start, driver, quietEnough)) return true;
        return HandleDriverRelinquishPhase(disposition, name, state, start, driver, quietEnough);
    }
}
