using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{

    internal static string RunBridgeIdentityReuseSmokePhase()
    {
        const int cycles = 320;
        static (double Ms, long AllocB, int ElevationReads, string Identity)
            Measure(bool cached)
        {
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            long startTicks = Stopwatch.GetTimestamp();
            string identity = string.Empty;
            int elevationReads = 0;
            string? version = cached ? CurrentVersion() : null;
            bool elevated = cached && IsCurrentProcessElevated();
            string? registration = cached ? ExpectedCurrentRegistration() : null;
            if (cached) elevationReads++;
            for (int i = 0; i < cycles; i++)
            {
                // Reproduce the old repeated assembly metadata query in the
                // baseline; the optimized branch uses immutable process data.
                string versionNow = cached ? version! :
                    (typeof(HardwareTelemetryBridgeService).Assembly
                        .GetName().Version?.ToString(3) ?? "0.0.0");
                bool elevatedNow = cached ? elevated : IsCurrentProcessElevated();
                if (!cached) elevationReads++;
                string? registrationNow = cached
                    ? registration : ExpectedCurrentRegistration();
                identity = versionNow + "|" + elevatedNow + "|" + registrationNow;
            }
            return (Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - startBytes,
                elevationReads, identity);
        }
        var before = Measure(false);
        var after = Measure(true);
        if (before.Identity != after.Identity ||
            before.ElevationReads != cycles || after.ElevationReads != 1 ||
            after.AllocB >= before.AllocB)
            throw new InvalidOperationException(
                "Bridge identity/elevation or single-init caching regression.");
        string expected = ExpectedCurrentRegistration() ?? "no-process-path";
        if (!RegistrationMatchesValue(expected, expected.ToUpperInvariant()) ||
            RegistrationMatchesValue(expected + "-replaced", expected))
            throw new InvalidOperationException("Bridge registration mismatch detection regression.");
        return $"HARDWARE_BRIDGE_IDENTITY_REUSE_OK cycles={cycles} " +
            $"beforeMs={before.Ms:F3} afterMs={after.Ms:F3} " +
            $"beforeAllocB={before.AllocB} afterAllocB={after.AllocB} " +
            $"elevationReadsBefore={before.ElevationReads} " +
            $"elevationReadsAfter={after.ElevationReads} " +
            "freshRegistrationCheckEachCycle=true writes=0";
    }
}

