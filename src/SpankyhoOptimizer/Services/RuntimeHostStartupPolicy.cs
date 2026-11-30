namespace SpankyhoOptimizer.Services;

public static class RuntimeHostStartupPolicy
{
    public static bool ShouldRunInSession(
        int sessionId,
        bool watchdog,
        bool watchdogLoop,
        bool hardwareBridge)
    {
        // Fan agent / fan watchdog are user-session runtimes. Historical elevated
        // scheduled tasks could start another copy in Session 0 and Local\ mutexes
        // do not span sessions, so both copies could stay alive at once.
        //
        // The hardware telemetry bridge is intentionally exempt: it may run in a
        // protected/elevated context and is designed to publish telemetry to the
        // user-session agent.
        return RuntimeHostNativeSessionPolicy.TryShouldRun(
            sessionId, watchdog, watchdogLoop, hardwareBridge, out bool native)
            ? native
            : ShouldRunInSessionFallback(sessionId, hardwareBridge);
    }

    public static bool ShouldRunInSessionFallback(int sessionId, bool hardwareBridge)
    {
        if (hardwareBridge)
            return true;

        return sessionId != 0;
    }
}
