using System;
using System.Diagnostics;
using System.Runtime;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer.RuntimeHost;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Pure, read-only launch probe for comparing framework-dependent
        // publishing strategies. No fan mutex, tasks, registry or HID access.
        if (HasArg(args, "--startup-probe"))
            return RunPolicyProbe(requireNative: true);

        if (HasArg(args, "--startup-probe-csharp"))
            return RunPolicyProbe(requireNative: false);

        if (HasArg(args, "--policy-bench-rust"))
            return RunPolicyBenchmark(useNative: true, args);

        if (HasArg(args, "--policy-bench-csharp"))
            return RunPolicyBenchmark(useNative: false, args);

        ConfigureLowOverheadProcess();

        bool watchdog = HasArg(args, "--fan-watchdog");
        bool watchdogLoop = HasArg(args, "--fan-watchdog-loop");
        bool aiAgent = HasArg(args, "--ai-agent");
        bool hardwareBridge = HasArg(args, "--hardware-telemetry-bridge");
        using var currentProcess = Process.GetCurrentProcess();
        int sessionId = currentProcess.SessionId;

        if (!RuntimeHostStartupPolicy.ShouldRunInSession(
                sessionId,
                watchdog,
                watchdogLoop,
                hardwareBridge))
        {
            try
            {
                LogService.Info(
                    "runtime-host",
                    $"RUNTIMEHOST_SESSION0_LEGACY_EXIT session={sessionId} watchdog={watchdog} watchdogLoop={watchdogLoop}");
            }
            catch
            {
            }

            return 0;
        }

        try
        {
            if (hardwareBridge)
            {
                return HardwareTelemetryBridgeService.RunAsync().GetAwaiter().GetResult() ? 0 : 1;
            }

            if (watchdogLoop)
            {
                FanProfileService.RunWatchdogLoopAsync().GetAwaiter().GetResult();
                return 0;
            }

            if (watchdog)
            {
                FanProfileService.EnsureAgentUpdated();
                FanProfileService.RunWatchdogAsync().GetAwaiter().GetResult();
                return 0;
            }

            if (aiAgent)
                FanProfileService.RunAiAgentAsync().GetAwaiter().GetResult();
            else
                FanProfileService.RunAgentAsync().GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex)
        {
            try { LogService.Error("runtime-host", "Runtime host terminated unexpectedly", ex); } catch { }
            return 1;
        }
        finally
        {
            // Also closes the read-only logical CPU PDH query on normal agent exit.
            AiSystemSmoothnessGuardService.StopSampling();
        }
    }

    private static int RunPolicyProbe(bool requireNative)
    {
        if (requireNative && !RuntimeHostNativeSessionPolicy.NativeExportAvailable)
            return 42;
        if (!RuntimeHostStartupPolicy.ShouldRunInSessionFallback(1, hardwareBridge: false))
            return 40;
        if (RuntimeHostStartupPolicy.ShouldRunInSessionFallback(0, hardwareBridge: false))
            return 43;
        if (!RuntimeHostStartupPolicy.ShouldRunInSessionFallback(0, hardwareBridge: true))
            return 44;
        if (requireNative && !RuntimeHostStartupPolicy.ShouldRunInSession(1, false, false, false))
            return 45;
        if (requireNative && RuntimeHostStartupPolicy.ShouldRunInSession(0, false, false, false))
            return 46;
        if (requireNative && !RuntimeHostStartupPolicy.ShouldRunInSession(0, false, false, true))
            return 47;
        if (requireNative)
        {
            for (int session = 0; session <= 1; session++)
            for (int watchdog = 0; watchdog <= 1; watchdog++)
            for (int watchdogLoop = 0; watchdogLoop <= 1; watchdogLoop++)
            for (int bridge = 0; bridge <= 1; bridge++)
            {
                bool native = RuntimeHostNativeSessionPolicy.TryShouldRun(
                    session, watchdog != 0, watchdogLoop != 0, bridge != 0, out bool nativeResult);
                if (!native || nativeResult != RuntimeHostStartupPolicy.ShouldRunInSessionFallback(session, bridge != 0))
                    return 49;
            }
        }
        return typeof(FanProfileService).Assembly.GetName().Name is null ? 41 : 0;
    }

    private static int RunPolicyBenchmark(bool useNative, string[] args)
    {
        int iterations = 1_000_000;
        foreach (string arg in args)
        {
            if (arg.StartsWith("--iterations=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(arg.AsSpan("--iterations=".Length), out int parsed)
                && parsed > 0)
                iterations = parsed;
        }
        if (useNative && !RuntimeHostNativeSessionPolicy.NativeExportAvailable)
            return 42;
        int checksum = 0;
        for (int i = 0; i < iterations; i++)
        {
            int session = i & 1;
            bool bridge = (i & 2) != 0;
            bool run = useNative
                ? RuntimeHostNativeSessionPolicy.TryShouldRun(session, false, false, bridge, out bool nativeResult)
                    && nativeResult
                : RuntimeHostStartupPolicy.ShouldRunInSessionFallback(session, bridge);
            checksum += run ? 1 : 0;
        }
        return checksum == iterations * 3 / 4 ? 0 : 48;
    }

    private static void ConfigureLowOverheadProcess()
    {
        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            currentProcess.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch { }
        try { GCSettings.LatencyMode = GCLatencyMode.Batch; } catch { }
    }

    private static bool HasArg(string[] args, string value)
    {
        foreach (string arg in args)
            if (string.Equals(arg, value, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
