using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    /// Proves the native power, DNS and task mutation calls against the live
    /// system and leaves it exactly as found. Values are written only on a scheme
    /// and a task this smoke created itself, both deleted afterwards; the active
    /// plan is never activated, so no live power setting changes.
    internal static async Task RunNativeMutationSmokeAsync()
    {
        if (!RustNativeCore.IsAvailable)
            throw new InvalidOperationException("Nativní jádro není dostupné.");

        var aliases = await ReadPowerAliasesAsync(CancellationToken.None).ConfigureAwait(false);
        if (!RustNativeCore.TryGetActivePowerScheme(out Guid activeBefore))
            throw new InvalidOperationException("Nelze přečíst aktivní power plán.");
        Guid[] schemesBefore = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);

        if (!TryDuplicateBalancedSchemeNative(aliases, out string tempScheme))
            throw new InvalidOperationException("PowerDuplicateScheme nevytvoil ověřovací schéma.");
        Guid temp = Guid.Parse(tempScheme);

        var samples = new (string Subgroup, string Setting, int Value)[]
        {
            ("SUB_DISK", "DISKIDLE", 0),
            ("SUB_VIDEO", "VIDEOIDLE", 0),
            ("SUB_SLEEP", "STANDBYIDLE", 0),
            ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100)
        };
        Exception? probeFailure = null;
        try
        {
            foreach (var sample in samples)
            {
                if (!TryWritePlanAcValueNative(tempScheme, sample.Subgroup, sample.Setting, sample.Value, aliases))
                    throw new InvalidOperationException(
                        $"PowerWriteACValueIndex {sample.Subgroup}/{sample.Setting} selhal.");
                if (!TryReadPlanAcValueNative(temp, sample.Subgroup, sample.Setting, aliases, out int read) ||
                    read != sample.Value)
                    throw new InvalidOperationException(
                        $"Read-back {sample.Subgroup}/{sample.Setting} vrátil {read}, očekáváno {sample.Value}.");
            }

            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                _ = TryWritePlanAcValueNative(tempScheme, samples[i].Subgroup, samples[i].Setting, samples[i].Value, aliases);
            nativeWatch.Stop();

            var toolWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                await RequirePowerCfgAsync(
                    $"/setacvalueindex {tempScheme} {samples[i].Subgroup} {samples[i].Setting} {samples[i].Value}",
                    CancellationToken.None).ConfigureAwait(false);
            toolWatch.Stop();
            LogService.Info("power",
                $"NATIVE_POWER_AB writes={samples.Length} nativeMs={nativeWatch.ElapsedMilliseconds} toolMs={toolWatch.ElapsedMilliseconds}");

            // The apply path reads the scheme inventory twice, so price that read
            // against the tool here and prove the two agree on the same set.
            var schemeNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] nativeSchemes = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);
            schemeNativeWatch.Stop();
            var schemeToolWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] toolSchemes = await ListPowerSchemeGuidsWithToolAsync().ConfigureAwait(false);
            schemeToolWatch.Stop();
            bool schemeParity = nativeSchemes.Order().SequenceEqual(toolSchemes.Order());
            LogService.Info("power",
                $"NATIVE_SCHEME_LIST nativeMs={schemeNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={schemeToolWatch.ElapsedMilliseconds} schemes={nativeSchemes.Length} " +
                $"toolSchemes={toolSchemes.Length} parity={(schemeParity ? "ok" : "MISMATCH")}");
            if (!schemeParity)
                throw new InvalidOperationException("Native inventura schémat neodpovídá powercfg /list.");

            // The restore paths now re-apply the active scheme natively. Proving
            // that without changing the live plan means writing the GUID that is
            // already active, which is the idempotent case: the read-back has to
            // answer the same GUID and the machine stays as found.
            if (!RustNativeCore.TrySetActivePowerScheme(activeBefore) ||
                !RustNativeCore.TryGetActivePowerScheme(out Guid reapplied) ||
                reapplied != activeBefore)
                throw new InvalidOperationException("Idempotentní aktivace stejného schématu neprošla.");
            LogService.Info("power", "NATIVE_SETACTIVE reapplied=ok");

            // The apply path takes its preflight from the native inventory now, so the
            // two must name the same active scheme and the same duplicates; the tool
            // preflight is the fail-closed reference it has to match.
            var preflightNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            PerformanceApplyPreflight? preflightNative = TryBuildPerformanceApplyPreflightNative();
            preflightNativeWatch.Stop();
            var preflightToolWatch = System.Diagnostics.Stopwatch.StartNew();
            var toolActive = await ProcessRunner.RunAsync(
                "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            var toolList = await ProcessRunner.RunAsync(
                "powercfg.exe", "/list", TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
            preflightToolWatch.Stop();
            PerformanceApplyPreflight preflightTool = BuildPerformanceApplyPreflight(
                toolActive.Success, toolActive.StdOut + toolActive.StdErr,
                toolList.Success, toolList.StdOut + "\n" + toolList.StdErr);
            bool preflightParity = preflightNative != null &&
                string.Equals(preflightNative.ActiveGuid, preflightTool.ActiveGuid, StringComparison.OrdinalIgnoreCase) &&
                preflightNative.ReusableGuids.Order()
                    .SequenceEqual(preflightTool.ReusableGuids.Order(), StringComparer.OrdinalIgnoreCase);
            LogService.Info("power",
                $"NATIVE_PREFLIGHT nativeMs={preflightNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={preflightToolWatch.ElapsedMilliseconds} " +
                $"reusable={(preflightNative is null ? "unreadable" : preflightNative.ReusableGuids.Length.ToString())} " +
                $"toolReusable={preflightTool.ReusableGuids.Length} active={preflightTool.ActiveGuid} " +
                $"parity={(preflightParity ? "ok" : "MISMATCH")}");
            if (!preflightParity)
                throw new InvalidOperationException("Nativní preflight neodpovídá preflightu z powercfg.");

            // Same comparison the apply path now makes after activating a plan: the
            // native read-back has to confirm the scheme that is genuinely active.
            if (!TryEnsureAppliedPowerSchemeReadbackNative(activeBefore.ToString("D")))
                throw new InvalidOperationException("Nativní read-back aktivního schématu nebyl dostupný.");
            LogService.Info("power", "NATIVE_READBACK active=ok");

            if (!RustNativeCore.TryFlushDnsCache(out int dnsCode) || dnsCode != 0)
                throw new InvalidOperationException($"DnsFlushResolverCache vrátil {dnsCode}.");
        }
        catch (Exception ex) { probeFailure = ex; }

        // Cleanup runs before any reported failure so a half-finished probe can
        // never leave the temporary scheme behind, and the first failure stays
        // authoritative instead of being replaced from a finally block.
        string? cleanupError = await TryRemoveProbeSchemeAndVerifyAsync(
            temp, schemesBefore, activeBefore).ConfigureAwait(false);
        if (probeFailure is not null) throw probeFailure;
        if (cleanupError is not null) throw new InvalidOperationException(cleanupError);

        await RunTaskMutationSmokeAsync().ConfigureAwait(false);
        LogService.Info("power", "NATIVE_MUTATION_SMOKE_OK scheme=temporary-deleted dns=flushed task=registered-deleted");
    }


}
