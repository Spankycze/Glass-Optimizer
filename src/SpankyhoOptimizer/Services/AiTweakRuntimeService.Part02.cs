using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{
    private async Task TickCoreAsync(AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, CancellationToken token, AiSystemPerformanceSample? suppliedSample = null)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var ownershipLease = await AcquireOwnershipLeaseAsync(token).ConfigureAwait(false);
            await TickJournalPhaseAsync(token);
            var (defs, enabled) = await TickDispatchPhaseAsync(
                config, realIdle, load, gameActive, token, suppliedSample);
            await TickHealthPhaseAsync(defs, enabled, token);
        }
        finally { _gate.Release(); }
    }


    private static string Target(TweakDefinition t) => $"{t.RegistryHive}|{t.RegistryPath}|{t.RegistryValueName}|{t.RegistryEnabledValue}";


}
