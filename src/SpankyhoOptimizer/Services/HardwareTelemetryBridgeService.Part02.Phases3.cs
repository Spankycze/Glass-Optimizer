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

    private static HardwareTelemetryBridgeSnapshot? TryReadFreshCorePhase(
        TimeSpan maxAge,
        bool requireCurrentVersion)
    {
        try
        {
            HardwareTelemetryBridgeSnapshot? snapshot = SnapshotReadCache.Read();
            if (snapshot == null)
                return null;

            DateTime nowUtc = DateTime.UtcNow;
            string currentVersion = CurrentVersion();
            if (RustNativeCore.TryTelemetryBridgeValidateSnapshotRead(
                snapshot.Elevated,
                SnapshotReadCache.LastWriteUtc,
                nowUtc,
                maxAge,
                requireCurrentVersion,
                snapshot.SchemaVersion,
                snapshot.Version,
                currentVersion,
                out bool nativeValid))
            {
                return nativeValid ? snapshot : null;
            }

            if (!snapshot.Elevated ||
                // The snapshot file's OS-stamped write time is the freshness
                // reference: the writing host's wall clock runs with a
                // per-process offset (28. 11.), its UpdatedUtc does not.
                !OverviewTemperatureReadingPolicy.IsFresh(
                    SnapshotReadCache.LastWriteUtc, nowUtc, maxAge))
            {
                return null;
            }

            if (requireCurrentVersion)
                return IsCurrentVersionSnapshot(snapshot, currentVersion)
                    ? snapshot
                    : null;

            return IsSnapshotCompatible(snapshot, currentVersion)
                ? snapshot
                : null;
        }
        catch
        {
            return null;
        }
    }
}

