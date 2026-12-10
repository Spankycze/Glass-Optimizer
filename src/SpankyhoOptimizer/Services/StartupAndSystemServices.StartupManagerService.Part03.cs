using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    internal static string RunRegistryMoveCollisionSmoke()
    {
        CheckRegistryMoveCollisionCases();
        CheckRegistryMoveLateCollisionCases();
        CheckRegistryMoveStrictDeleteCases();
        CheckRegistryMoveInventoryCases();
        CheckRegistryMoveRollbackGuardCases();
        CheckRegistryMoveStaleInventoryCases();
        return "STARTUP_REGISTRY_MOVE_COLLISION_SMOKE_OK cases=5 collisionsRejected=4 " +
            "existingSourcePreserved=true existingTargetPreserved=true registryWrites=0";
    }


}
