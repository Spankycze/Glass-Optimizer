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

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private static bool AnyOwnedAppReopenedPhase(Dictionary<string, Owner> owners, Func<string, bool> isRunning, ulong checkedNames, int index)
    {
        foreach (Owner owner in owners.Values)
        {
            // Must advance even for a known duplicate that is skipped, so
            // any later unknown-key fallback sees ALL earlier owners.
            int priorLimit = index++;
            int slot = OwnerProbeIndex(owner.AppKey);
            if (slot >= 0 && slot < 64)
            {
                ulong flag = 1UL << slot;
                if ((checkedNames & flag) != 0) continue;
                checkedNames |= flag;
            }
            else
            {
                // Defensive fallback for malformed or synthetic owner keys.
                bool seen = false;
                int priorIndex = 0;
                foreach (Owner earlier in owners.Values)
                {
                    if (priorIndex++ >= priorLimit) break;
                    if (owner.AppKey.Equals(earlier.AppKey,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        seen = true;
                        break;
                    }
                }
                if (seen) continue;
            }
            if (isRunning(owner.AppKey)) return true;
        }
        return false;
    }
}
