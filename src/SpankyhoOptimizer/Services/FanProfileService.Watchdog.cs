using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{
    public static void StartAgentIfNeeded()
    {
        try
        {
            if (!LianLiSlInfinityService.Detect().Present)
            {
                StartAiAgentIfNeeded();
                return;
            }
            if (IsHeartbeatFresh(TimeSpan.FromSeconds(20)))
                return;

            string exe = ResolveRuntimeHostPath();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

            _ = ProcessRunner.StartDetached(
                exe,
                "--fan-agent",
                useShellExecute: false);
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan agent start failed", ex);
        }
    }

    public static void StartAiAgentIfNeeded()
    {
        try
        {
            string exe = ResolveRuntimeHostPath();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;
            _ = ProcessRunner.StartDetached(exe, "--ai-agent", useShellExecute: false);
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system", "AI agent start failed", ex);
        }
    }

    // Watchdog checks this small protocol repeatedly while preserving fan
    // control liveness. Never allocate from an untrusted/unbounded heartbeat.
    // The agent emits PID|UTC-O (about 32 bytes) every ten seconds.
    private const int MaxHeartbeatBytes = 96;

    private static bool TryParseHeartbeatPayload(string payload, out int pid,
        out DateTime reportedUtc)
    {
        pid = 0;
        reportedUtc = default;
        int separator = payload.IndexOf('|');
        if (separator <= 0 || separator >= payload.Length - 1 ||
            payload.IndexOf('|', separator + 1) >= 0 ||
            !int.TryParse(payload.AsSpan(0, separator), NumberStyles.None,
                CultureInfo.InvariantCulture, out pid) || pid <= 0)
            return false;
        return DateTime.TryParseExact(payload.AsSpan(separator + 1), "O",
            CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind,
            out reportedUtc) &&
            reportedUtc.Kind == DateTimeKind.Utc && reportedUtc.Ticks > 0;
    }

    private static bool TryReadHeartbeatPid(string path, out int pid,
        out DateTime reportedUtc)
    {
        pid = 0;
        reportedUtc = default;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        if (stream.Length <= 0 || stream.Length > MaxHeartbeatBytes)
            return false;
        // Read at most limit+1 regardless of changes after Length.
        Span<byte> bytes = stackalloc byte[MaxHeartbeatBytes + 1];
        int count = 0;
        while (count < bytes.Length)
        {
            int read = stream.Read(bytes[count..]);
            if (read == 0) break;
            count += read;
        }
        if (count == 0 || count > MaxHeartbeatBytes) return false;
        if (RustNativeCore.TryFanWatchdogParseHeartbeatBytes(
                bytes[..count], out bool nativeValid, out pid, out reportedUtc))
            return nativeValid;
        for (int i = 0; i < count; i++)
            if (bytes[i] < 0x20 || bytes[i] > 0x7e) return false;
        return TryParseHeartbeatPayload(
            System.Text.Encoding.ASCII.GetString(bytes[..count]),
            out pid, out reportedUtc);
    }

    private static bool IsHeartbeatEvidenceFresh(DateTime fileWriteUtc,
        DateTime reportedUtc, DateTime nowUtc, TimeSpan maxAge)
    {
        if (RustNativeCore.TryFanWatchdogIsHeartbeatEvidenceFresh(
                fileWriteUtc, reportedUtc, nowUtc, maxAge, out bool fresh))
            return fresh;
        return FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(fileWriteUtc, nowUtc, maxAge) &&
               FanWatchdogLoopPolicy.IsHeartbeatTimestampFresh(reportedUtc, nowUtc, maxAge) &&
               // A touched file must not refresh an old payload. Allow minor clock
               // and filesystem timestamp granularity differences.
               reportedUtc <= fileWriteUtc.AddSeconds(2);
    }


}

internal sealed class FanAgentHealthPublisher : IAsyncDisposable
{
    private readonly string _path;
    private readonly string? _directory;
    private readonly LatestOnlyAsyncWorkLane<FanAgentHealth> _lane;

    internal FanAgentHealthPublisher(string path)
    {
        _path = path;
        _directory = Path.GetDirectoryName(path);
        _lane = new LatestOnlyAsyncWorkLane<FanAgentHealth>(
            (health, _) =>
            {
                if (!string.IsNullOrWhiteSpace(_directory))
                    Directory.CreateDirectory(_directory);
                AtomicFileService.WriteText(_path, JsonSerializer.Serialize(
                    health, FanAgentCompactJsonContext.Default.FanAgentHealth));
                return Task.CompletedTask;
            },
            ex => LogService.Error("lianli", "Fan health status write failed", ex),
            CancellationToken.None,
            completePendingOnDispose: true);
    }

    internal bool Publish(FanAgentHealth health) =>
        _lane.Submit(health with { Rpms = (int[])health.Rpms.Clone() });

    public async ValueTask DisposeAsync() =>
        await _lane.DisposeAsync().ConfigureAwait(false);
}
