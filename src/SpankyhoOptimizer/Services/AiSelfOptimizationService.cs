using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed record AiSelfOptimizationHealth(
    DateTime UpdatedUtc,
    bool Enabled,
    double ProcessCpuPercent,
    double WorkingSetMb,
    int Threads,
    int Handles,
    double ManagedMemoryMb,
    double PressureScore,
    int MaintenanceIntervalSeconds,
    string State);

public sealed partial class AiSelfOptimizationService
{
    // Processor topology is stable throughout the lifetime of the agent.
    // Avoid reevaluating Environment.ProcessorCount on each native sample.
    private static readonly int ProcessCpuNormalizationCores = Math.Max(1, Environment.ProcessorCount);
    private readonly bool _suppressHealthWrites;
    public AiSelfOptimizationService() { }
    internal AiSelfOptimizationService(bool suppressHealthWrites) =>
        _suppressHealthWrites = suppressHealthWrites;

    private static readonly string HealthPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer",
        "ai-self-optimization-health.json");
    private static readonly ObservedJsonSnapshotCache<AiSelfOptimizationHealth> HealthSnapshot = new(HealthPath);

    private DateTime _lastSampleUtc = DateTime.MinValue;
    private long _lastSampleTimestamp;
    private TimeSpan _lastCpu = TimeSpan.Zero;
    private int _maintenanceIntervalSeconds = 60;
    private double _cpuEwma;
    private bool _hasEwmaSample;
    private double _ramEwma;
    private double _lastWorkingSetMb;
    private int _lastHandleCount;
    private double _ramGrowthEwmaPerMinute;
    private double _handleGrowthEwmaPerMinute;
    private int _pressureStreak;
    private int _calmStreak;
    private bool? _lastEnabledState;
    private readonly record struct HealthFingerprint(
        bool Enabled, double Cpu, double WorkingSetMb, int Threads,
        int Handles, double ManagedMemoryMb, double Pressure,
        int MaintenanceIntervalSeconds, string State);

    // Value-type equality avoids boxing all eight numbers and allocating
    // a formatted string at every pressure sample before the 2-minute
    // persisted-health write throttle has even been evaluated.
    private HealthFingerprint? _lastHealthFingerprint;
    private long _lastHealthWriteStamp; // monotonic persistence throttle
    // Published by this FanAgent process only after an atomic health write.
    // Reuse this immutable record for same-loop consumers instead of stat-ing
    // and parsing the same JSON via the read-only cross-process bridge.
    private AiSelfOptimizationHealth? _currentHealth;
    internal AiSelfOptimizationHealth? CurrentHealth => _currentHealth;

    public int Sample(bool enabled) => Sample(enabled, AiWorkloadClass.Unknown);

    public int Sample(bool enabled, AiWorkloadClass workload)
    {
        var gate = SampleGatePhase(enabled, workload);
        if (gate.Handled) return _maintenanceIntervalSeconds;
        return SampleMeasurePhase(workload, gate.SampleTimestamp, gate.SinceLastSampleMs, gate.ValidEpoch);
    }
}
