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

public sealed record HardwareTelemetryBridgeSnapshot(
    DateTime UpdatedUtc,
    int ProcessId,
    string Version,
    bool Elevated,
    double? CpuTempC,
    string CpuSensor,
    string CpuName,
    double? CpuLoadPercent,
    double? EffectiveClockMHz,
    double? PackagePowerW,
    int? SchemaVersion = null,
    double? MotherboardTempC = null,
    string? MotherboardSensor = null);

public static partial class HardwareTelemetryBridgeService
{
    public const string TaskName = @"\SpankyhoOptimizer-HardwareTelemetryBridge";
    internal const int CurrentSchemaVersion = 1;
    private static readonly Version LegacySchemaMinimumVersion = new(15, 4, 594);
    // Assembly identity cannot change inside a running process. Also used by
    // the frequently called cross-process snapshot compatibility reader.
    private static readonly string ProcessAssemblyVersion =
        typeof(HardwareTelemetryBridgeService).Assembly
            .GetName().Version?.ToString(3) ?? "0.0.0";
    private const string MutexName = @"Global\SpankyhoOptimizer.HardwareTelemetryBridge";
    private static readonly string BridgeRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "SpankyhoOptimizer",
        "HardwareBridge");

    public static readonly string SnapshotPath =
        Path.Combine(BridgeRoot, "hardware-telemetry-bridge.json");
    // A bridge snapshot is written every two seconds; its atomic temp path never changes.
    private static readonly string SnapshotTempPath = SnapshotPath + ".tmp";
    private const int SnapshotRenameAttempts = 3;
    // Cache method-group delegates; do not allocate a new closure every 2s.
    // The writer avoids redundant CreateDirectory calls on the 2-second loop.
    private static readonly SnapshotDirectoryWriter SnapshotTempWriter = new();
    private static readonly Action<string, string, bool> SnapshotMove = File.Move;
    private static readonly Action<int> SnapshotBackoff = Thread.Sleep;
    private static readonly HardwareTelemetrySnapshotReadCache SnapshotReadCache = new(SnapshotPath);

    public static readonly string RegistrationPath =
        Path.Combine(BridgeRoot, "current.registration");

    public static readonly string TaskXmlPath =
        Path.Combine(BridgeRoot, "hardware-telemetry-bridge-task.xml");

    // Only the scheduled SYSTEM telemetry bridge may write the protected
    // Program Files snapshot. Reject interactive/non-SYSTEM launches BEFORE
    // opening the Global mutex or touching bridge sensor/file resources.
    internal static bool IsAuthorizedBridgePrincipal(SecurityIdentifier? sid) =>
        sid?.IsWellKnown(WellKnownSidType.LocalSystemSid) == true;

    private static bool IsCurrentBridgePrincipalAuthorized()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return IsAuthorizedBridgePrincipal(identity.User);
        }
        catch { return false; } // Privilege checks always fail closed.
    }


    // Isolated test of the *same* worker-thread dispatch used by production.
    // No protected directory, SYSTEM principal, sensors or fan hardware accessed.
    internal static string RunBridgeMutexThreadAffinitySmoke()
    {
        string name = @"Local\SpankyBridgeMutexSmoke-" + Guid.NewGuid().ToString("N");
        using var entered = new ManualResetEventSlim(false);
        using var cancellation = new CancellationTokenSource();
        int beforeThread = 0, afterThread = 0;
        Task<bool> worker = RunOnBridgeThread(() =>
        {
            using var mutex = new Mutex(false, name);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Bridge thread could not acquire isolated mutex.");
            try
            {
                beforeThread = Environment.CurrentManagedThreadId;
                entered.Set();
                if (!cancellation.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2)))
                    throw new TimeoutException("Bridge wait did not wake after cancellation.");
                afterThread = Environment.CurrentManagedThreadId;
                return true;
            }
            finally { mutex.ReleaseMutex(); }
        });
        try
        {
            if (!entered.Wait(TimeSpan.FromSeconds(3)))
                throw new TimeoutException("Synthetic bridge worker did not enter mutex.");
            using var contender = new Mutex(false, name);
            if (contender.WaitOne(0))
            {
                contender.ReleaseMutex();
                throw new InvalidOperationException("Bridge allowed a second mutex owner.");
            }
            cancellation.Cancel();
            if (!worker.GetAwaiter().GetResult() ||
                beforeThread == 0 || beforeThread != afterThread)
                throw new InvalidOperationException("Bridge worker migrated while holding the mutex.");
            if (!contender.WaitOne(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Bridge mutex was not released after worker stopped.");
            contender.ReleaseMutex();
        }
        finally { cancellation.Cancel(); }
        return $"HARDWARE_BRIDGE_MUTEX_AFFINITY_OK sameThread=true " +
            $"threadId={beforeThread} competingWriterBlocked=true " +
            "cancelSignaled=true mutexReleased=true protectedWrites=0 sensors=0";
    }

    // Synthetic cancellation of mutex contention, with the existing writer
    // held by another dedicated OS thread. No SYSTEM bridge/fan resources.
    internal static string RunBridgeMutexCancellationSmoke()
    {
        string name = @"Local\SpankyBridgeCancelSmoke-" + Guid.NewGuid().ToString("N");
        using var ownerEntered = new ManualResetEventSlim(false);
        using var ownerRelease = new ManualResetEventSlim(false);
        using var waiterStarted = new ManualResetEventSlim(false);
        using var cancellation = new CancellationTokenSource();

        Task<bool>? owner = null;
        try
        {
            (owner, var timeoutWaitMs) = RunBridgeMutexOwnerTimeoutPhaseAsync(name, ownerEntered, ownerRelease, cancellation);
            return RunBridgeMutexWaiterPhaseAsync(name, ownerEntered, ownerRelease, waiterStarted, cancellation, owner, timeoutWaitMs);
        }
        finally
        {
            cancellation.Cancel();
            ownerRelease.Set();
            _ = owner?.Wait(TimeSpan.FromSeconds(5));
        }
    }


}
