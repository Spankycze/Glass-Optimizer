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

internal static partial class AiThirdPartyIdlePolicy
{

    private static void CheckIdlePolicyStartupCasesPart1Phase(DateTime now, StartupEntry genuineSpotify, StartupEntry fakeUpdater)
    {
        if (!IsFailedOffRestoreCoolingDown(false, 1,
                now.AddSeconds(-29), now) ||
            IsFailedOffRestoreCoolingDown(false, 1,
                now.AddSeconds(-30), now) ||
            IsFailedOffRestoreCoolingDown(true, 1,
                now.AddSeconds(-1), now) ||
            IsFailedOffRestoreCoolingDown(false, 0,
                now.AddSeconds(-1), now) ||
            IsFailedOffRestoreCoolingDown(false, 2,
                now.AddSeconds(1), now) ||
            IsFailedOffRestoreCoolingDown(false, 2,
                DateTime.SpecifyKind(now, DateTimeKind.Local), now) ||
            !CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(-29), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(-30), now) ||
            CanThrottleDisabledIdleTick(true, 0, 0,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 1, 0,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 1,
                now.AddSeconds(-1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0,
                now.AddSeconds(1), now) ||
            CanThrottleDisabledIdleTick(false, 0, 0, default, now) ||
            NeedsStartupInventory(false, false) ||
            !NeedsStartupInventory(false, true) ||
            !NeedsStartupInventory(true, false) ||
            NeedsStartupInventory(true, false, false) ||
            !NeedsStartupInventory(false, true, false) ||
            !NeedsStartupInventory(true, false, true) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, false, true, 0, false, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 3, false, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, true, false),
                false) ||
            NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, false, true),
                false) ||
            !NeedsStartupInventory(
                MayIntroduceChange(true, false, true, 3, true, true),
                true) ||
            !NeedsStartupInventory(
                MayIntroduceChange(true, true, false, 0, false, false),
                false) ||
            !CanSkipUnownedInventory(true, false, true, 0, 0) ||
            !CanSkipUnownedInventory(true, true, false, 0, 0) ||
            CanSkipUnownedInventory(true, true, true, 0, 0) ||
            CanSkipUnownedInventory(false, false, false, 0, 0) ||
            CanSkipUnownedInventory(true, false, true, 1, 0) ||
            CanSkipUnownedInventory(true, false, true, 0, 1) ||
            CanSkipUnownedInventory(true, true, false, 1, 0) ||
            CanSkipUnownedInventory(true, true, false, 0, 1) ||
            IsOwnedRecoveryProbeDue(0, default, now) ||
            !IsOwnedRecoveryProbeDue(1, default, now))
            throw new InvalidOperationException("AI third-party startup/task identity regressed.");
    }
}

