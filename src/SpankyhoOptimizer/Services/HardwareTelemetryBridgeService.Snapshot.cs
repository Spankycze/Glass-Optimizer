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
    internal static bool IsCurrentVersionSnapshot(
        HardwareTelemetryBridgeSnapshot snapshot,
        string currentVersion) =>
        snapshot.Elevated &&
        string.Equals(
            snapshot.Version,
            currentVersion,
            StringComparison.OrdinalIgnoreCase);

    internal static bool IsSnapshotCompatible(
        HardwareTelemetryBridgeSnapshot snapshot,
        string currentVersion)
    {
        if (snapshot.SchemaVersion == CurrentSchemaVersion)
            return true;

        if (snapshot.SchemaVersion is not null and not 0)
            return false;

        if (!Version.TryParse(snapshot.Version, out Version? bridgeVersion) ||
            !Version.TryParse(currentVersion, out Version? appVersion))
        {
            return false;
        }

        if (bridgeVersion < LegacySchemaMinimumVersion ||
            bridgeVersion.Major != appVersion.Major ||
            bridgeVersion.Minor != appVersion.Minor ||
            bridgeVersion > appVersion)
        {
            return false;
        }

        return appVersion.Build - bridgeVersion.Build <= 2;
    }

    private static int _registrationInProgress;

    /// Read-only task-registration verdict. Absent means a trusted source
    /// CONFIRMED the task does not exist - creation may proceed. Unverifiable
    /// keeps the historical fail-closed behaviour for existing tasks.
    internal enum TaskRegistrationVerdict
    {
        Present,
        Absent,
        Unverifiable
    }

    public static void EnsureRegisteredBestEffort(string runtimeHostPath)
    {
        // Avoid claiming the single-flight gate for an ordinary unelevated
        // caller. Only privileged startup can register the protected task.
        bool elevated = IsCurrentProcessElevated();
        bool validHost = !string.IsNullOrWhiteSpace(runtimeHostPath) &&
            File.Exists(runtimeHostPath) && IsTrustedSourcePath(runtimeHostPath);
        // A silently closed gate is indistinguishable from an unreachable one;
        // the 28. 11. provisioning investigation needed this evidence. The
        // setup module is intentional: INFO records for hot hardware modules
        // are dropped outside performance diagnostics.
        LogService.Info("setup",
            $"HARDWARE_BRIDGE_GATE elevated={elevated} validHost={validHost} " +
            $"exists={File.Exists(runtimeHostPath)} path={runtimeHostPath}");
        if (!ShouldClaimRegistrationGate(elevated, validHost)) return;
        // App startup and FanProfile startup can race; do not run competing
        // SYSTEM task Query/End/Create/Run sequences within this process.
        if (!TryEnterRegistration()) return;
        try { EnsureRegisteredCore(runtimeHostPath); }
        finally { ExitRegistration(); }
    }

    internal static bool TryEnterRegistration() =>
        Interlocked.CompareExchange(ref _registrationInProgress, 1, 0) == 0;

    internal static void ExitRegistration() => Volatile.Write(ref _registrationInProgress, 0);

    // Verify that a registration attempt is never started after an untrusted
    // call, and that the gate is released for the next legitimate attempt.
    internal static bool ShouldClaimRegistrationGate(bool elevated, bool validHost) =>
        elevated && validHost;


    // This writer is confined to the single SYSTEM mutex owner. A successful
    // directory prepare is reused across ticks; deletion between ticks is
    // repaired on the same tick, while non-recoverable failures retain their
    // original exception in InnerException with an actionable stage label.
    private sealed class SnapshotDirectoryWriter
    {
        private bool _ready;
        internal int DirectoryPrepareCount { get; private set; }

        internal void EnsureReady(string folder)
        {
            if (_ready) return;
            Directory.CreateDirectory(folder);
            _ready = true;
            DirectoryPrepareCount++;
        }

        internal void WriteTemp(string folder, string path, byte[] bytes)
        {
            string stage = "ensure-directory";
            try
            {
                EnsureReady(folder);
                stage = "write-temp";
                try { File.WriteAllBytes(path, bytes); }
                catch (DirectoryNotFoundException)
                {
                    // A cleaner or updater removed the directory after the
                    // first tick; recreate and retry once without resetting
                    // or altering the last-good committed JSON snapshot.
                    _ready = false;
                    stage = "recreate-directory";
                    EnsureReady(folder);
                    stage = "retry-write-temp";
                    File.WriteAllBytes(path, bytes);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("HARDWARE_BRIDGE_SNAPSHOT_IO stage=" + stage, ex);
            }
        }
    }


}
