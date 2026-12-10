using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsFeatureStateService
{

    private static Dictionary<string, bool> ReadClientSnapshotNativePhase()
    {
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // NativeCore reads Win32_OptionalFeature through the same CIM namespace and
        // falls back to DISM API when WMI is unavailable; a null result means both
        // reads failed, so every feature keeps its existing process fallback.
        var rows = RustNativeCore.TryGetOptionalFeatureStates();
        if (rows is null)
        {
            LogService.Error("features", "Native optional-feature snapshot unavailable; process fallback will be used.");
            return map;
        }
        foreach (var (name, installState) in rows)
        {
            if (installState < 0) continue;
            map[name] = installState == 1;
        }

        // Win32_OptionalFeature may omit features that are disabled or unavailable on
        // the current edition. For the known feature set used by tweak detection,
        // an omitted item from a successful query is effectively disabled and should
        // not trigger a 1-2 second DISM fallback on the UI/background detect path.
        string[] known =
        {
            "Microsoft-Hyper-V-All",
            "VirtualMachinePlatform",
            "HypervisorPlatform",
            "SMB1Protocol"
        };
        foreach (string name in known)
            map.TryAdd(name, false);
        return map;
    }
}

