using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Learns, per local day-of-week and hour, how often the user is active or
/// gaming. Used only to DEFER new optional maintenance/A/B/A trials into
/// historically quiet hours. It never mutates Windows or the power plan.
/// </summary>
internal sealed partial class AiWorkloadForecastService
{
    private const int Buckets = 7 * 24;
    private const double Alpha = 0.05;          // ~20 samples of memory per bucket
    private const int MinSamples = 30;          // 30 one-minute samples before trusting a bucket
    private const double BusyThreshold = 0.70;
    private static readonly TimeSpan SampleInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PersistInterval = TimeSpan.FromMinutes(10);

    private static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-workload-forecast.json");

    private readonly string? _path;
    private double[] _active = new double[Buckets];
    private double[] _game = new double[Buckets];
    private int[] _count = new int[Buckets];
    private RustNativeCore.AiWorkloadForecastHandle? _native;
    private long _lastSampleStamp;
    private long _lastPersistStamp;
    private bool _dirty;
    private (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity)? _statistics;

    public AiWorkloadForecastService() : this(DefaultPath) { }

    // path == null: in-memory only (smoke).
    internal AiWorkloadForecastService(string? path)
    {
        _path = path;
        _native = RustNativeCore.CreateAiWorkloadForecast();
        Load();
    }

    private sealed record State(double[] Active, double[] Game, int[] Count);

    private static int Bucket(DateTime local) => (int)local.DayOfWeek * 24 + local.Hour;

    /// <summary>Records at most one sample per minute (monotonic throttle).</summary>
    public void Record(DateTime local, bool userActive, bool gameActive)
    {
        long stamp = Stopwatch.GetTimestamp();
        if (_lastSampleStamp != 0 &&
            Stopwatch.GetElapsedTime(_lastSampleStamp, stamp) < SampleInterval)
            return;
        _lastSampleStamp = stamp;
        Add(local, userActive || gameActive, gameActive);

        if (_lastPersistStamp == 0) _lastPersistStamp = stamp;
        else if (Stopwatch.GetElapsedTime(_lastPersistStamp, stamp) >= PersistInterval)
        {
            _lastPersistStamp = stamp;
            Persist();
        }
    }

    internal void Add(DateTime local, bool active, bool game)
    {
        _statistics = null;
        int bucket = Bucket(local);
        if (_native is not null)
        {
            if (RustNativeCore.AddAiWorkloadForecast(_native, bucket, active, game))
            {
                _dirty = true;
                return;
            }
            UseManagedFallback();
        }

        ManagedAdd(bucket, active, game);
        _dirty = true;
    }

    /// <summary>
    /// True when the current or next hour is learned (enough samples) and the
    /// user is usually active or gaming then. Unknown hours never defer work.
    /// </summary>
    public bool ExpectsActivitySoon(DateTime local)
    {
        int currentBucket = Bucket(local);
        int nextBucket = Bucket(local.AddHours(1));
        if (_native is not null)
        {
            if (RustNativeCore.TryAiWorkloadForecastExpectsActivitySoon(
                    _native, currentBucket, nextBucket, out bool expectsActivitySoon))
                return expectsActivitySoon;
            UseManagedFallback();
        }

        return IsBusy(currentBucket) || IsBusy(nextBucket);
    }

    /// <summary>
    /// Get statistics about learned patterns for UI display.
    /// </summary>
    public (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity) GetStatistics()
    {
        return GetStatisticsPhase();
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path)) return;
        try
        {
            State? s = JsonSerializer.Deserialize<State>(File.ReadAllBytes(_path));
            if (s?.Active?.Length == Buckets && s.Game?.Length == Buckets && s.Count?.Length == Buckets)
            {
                for (int i = 0; i < Buckets; i++)
                {
                    // Reject corrupt values instead of trusting them.
                    if (!(s.Active[i] is >= 0 and <= 1) || !(s.Game[i] is >= 0 and <= 1) || s.Count[i] < 0)
                        return;
                }
                _active = s.Active; _game = s.Game; _count = s.Count;
                _statistics = null;
                if (_native is not null &&
                    !RustNativeCore.LoadAiWorkloadForecast(_native, _active, _game, _count))
                {
                    _native.Dispose();
                    _native = null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Corrupt/unreadable model: start fresh, the model is advisory only.
        }
    }

    public void Persist()
    {
        if (_path is null || !_dirty) return;
        PersistPhase();
    }

    private void ManagedAdd(int bucket, bool active, bool game)
    {
        if (_count[bucket] == 0)
        {
            _active[bucket] = active ? 1 : 0;
            _game[bucket] = game ? 1 : 0;
        }
        else
        {
            _active[bucket] += Alpha * ((active ? 1 : 0) - _active[bucket]);
            _game[bucket] += Alpha * ((game ? 1 : 0) - _game[bucket]);
        }
        if (_count[bucket] < int.MaxValue) _count[bucket]++;
    }

    private bool IsBusy(int b)
    {
        if (_count[b] < MinSamples) return false;
        double p = Math.Max(_active[b], _game[b]);
        if (p < BusyThreshold) return false;
        // One-sided 90% normal lower bound. A bucket near the threshold must
        // collect more samples before it may defer AI maintenance; 30 noisy
        // samples are not enough.
        double standardError = Math.Sqrt(Math.Max(0, p * (1 - p)) / _count[b]);
        return p - 1.28 * standardError >= BusyThreshold - 0.10;
    }

    private void UseManagedFallback()
    {
        _statistics = null;
        if (_native is null) return;
        if (RustNativeCore.TryReadAiWorkloadForecastState(
                _native, out double[] active, out double[] game, out int[] count))
        {
            _active = active;
            _game = game;
            _count = count;
        }
        // The wrapper zero-initialises its out parameters, so a failed export
        // must not be assigned: the retained managed model is older at worst,
        // while the zeroes would silently delete every learned bucket.
        _native.Dispose();
        _native = null;
    }

    internal static string RunFunctionalSmoke()
    {
        return RunFunctionalSmokePhase();
    }
}
