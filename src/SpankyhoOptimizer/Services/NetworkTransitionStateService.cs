using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// The sole consumer needs the combined diagnostic text; keep one invocation.
internal sealed record NetworkTransitionState(ProcessResult Combined);

internal static partial class NetworkTransitionStateService
{
    private static readonly object Gate = new();
    private static Task<NetworkTransitionState>? _inFlight;
    private static NetworkTransitionState? _cache;
    private static DateTime _cacheAt;
    private static int _generation;
    private static int _loadCount;
    private const string PersistentKey = "network-transition-v2";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(90);

    internal static int LoadCountForDiagnostics => Volatile.Read(ref _loadCount);

    internal static void Invalidate()
    {
        lock (Gate)
        {
            // Prevent an older in-flight netsh result from recreating the
            // persistent file after this invalidation removes it.
            _generation++;
            _cache = null;
            _cacheAt = default;
            _inFlight = null;
            PersistentHardwareCacheService.Remove(PersistentKey);
        }
    }

    private static bool IsCacheFresh(DateTime nowUtc)
    {
        if (RustNativeCore.TryIsNetTransitionCacheFresh(
                _cache is not null, _cacheAt, nowUtc, CacheTtl, out bool nativeFresh))
            return nativeFresh;
        return _cache != null && nowUtc - _cacheAt < CacheTtl;
    }

    private static bool IsSnapshotCacheable(ProcessResult combined)
    {
        if (RustNativeCore.TryIsNetTransitionSnapshotCacheable(
                combined.Success, combined.StdOut, out bool nativeCacheable))
            return nativeCacheable;
        return combined.Success && !string.IsNullOrWhiteSpace(combined.StdOut);
    }

    internal static Task<NetworkTransitionState> GetAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (Gate)
        {
            if (IsCacheFresh(DateTime.UtcNow))
                return Task.FromResult(_cache!);

            if (_inFlight == null)
            {
                // Start the persistent JSON read on a worker as well. The old
                // GetAsync parsed the file synchronously on its caller (often
                // the WinUI dispatcher) before coalescing requests.
                var created = Task.Run(LoadOrRestoreAsync);
                _inFlight = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (Gate)
                    {
                        if (ReferenceEquals(_inFlight, created))
                            _inFlight = null;
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            return _inFlight.WaitAsync(token);
        }
    }

    private static async Task<NetworkTransitionState> LoadOrRestoreAsync()
    {
        return await LoadOrRestoreAsyncPhase();
    }

    internal static async Task RunSingleFlightSmokeAsync(CancellationToken token)
    {
        Invalidate();
        int before = LoadCountForDiagnostics;
        var calls = new[]
        {
            GetAsync(token),
            GetAsync(token),
            GetAsync(token),
            GetAsync(token)
        };
        var results = await Task.WhenAll(calls).ConfigureAwait(false);
        int loads = LoadCountForDiagnostics - before;
        if (loads != 1)
            throw new InvalidOperationException($"Network transition single-flight failed: loads={loads}.");
        if (results.Any(x => x is null))
            throw new InvalidOperationException("Network transition single-flight returned a null snapshot.");

        await RunSingleFlightSmokeAsyncPhase(token);
    }

    // A single read-only netsh -f invocation preserves native Windows output
    // (including localized labels) without five separate process launches.
    private static readonly string[] ReadOnlyCommands =
    [
        "int teredo show state",
        "int ipv6 isatap show state",
        "int ipv6 6to4 show state",
        "int ipv6 show privacy",
        "int ipv6 show global"
    ];

    private static async Task<ProcessResult> RunBatchedNetshAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string directory = Path.Combine(Path.GetTempPath(),
            "SpankyNetTransition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string script = Path.Combine(directory, "read-only.netsh");
            await File.WriteAllLinesAsync(script, ReadOnlyCommands,
                System.Text.Encoding.ASCII, token).ConfigureAwait(false);
            return await ProcessRunner.RunAsync("netsh.exe", "-f \"" + script + "\"",
                TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception ex)
            {
                LogService.Info("performance", "netsh read-only staging cleanup: " + ex.Message);
            }
        }
    }

    internal static async Task RunBatchParitySmokeAsync(CancellationToken token)
    {
        await RunBatchParitySmokeAsyncPhase(token);
    }

    private static async Task<NetworkTransitionState> LoadAsync(int generation)
    {
        Interlocked.Increment(ref _loadCount);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var state = new NetworkTransitionState(await RunBatchedNetshAsync(CancellationToken.None)
            .ConfigureAwait(false));

        // Transient failures must never enter persistent/memory cache: otherwise
        // the diagnostic may incorrectly report the device as healthy for 90s.
        if (state.Combined.Success && IsSnapshotCacheable(state.Combined))
        {
            lock (Gate)
            {
                if (generation == _generation)
                {
                    // Commit and invalidate use one lock; a completed older
                    // netsh invocation can never recreate an invalidated file.
                    PersistentHardwareCacheService.WriteMachineStable(PersistentKey, state);
                    _cache = state;
                    _cacheAt = DateTime.UtcNow;
                }
            }
        }

        LogService.Info("performance", $"NETWORK_TRANSITION_SNAPSHOT ms={sw.ElapsedMilliseconds}");
        return state;
    }
}
