using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    // ai_smart_runtime.rs ABI v1. Inline blittable records, no arrays or managed
    // references in tick state. All decisions fail by throwing, never by a
    // zero fan-bias fallback. DateTime comparisons use ticks, not Kind.
    [StructLayout(LayoutKind.Sequential)]
    internal struct SmartBaseline
    {
        public double Temp, Power, Load, Rpm, Clock;
        public long Updated;
        public int Samples, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SmartState
    {
        public double PreviousTemp, Trend, Anomaly;
        public long PreviousTicks, AnomalyTicks, ConfidenceTicks;
        public int PreviousPresent, AnomalyVotes, ConfidenceWorkload, StableSamples;
        public int PreviousKind, AnomalyKind, ConfidenceKind, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SmartInput
    {
        public SmartBaseline Baseline;
        public long Now, LastModelTicks;
        public double Temp, Power, Clock, Load, Rpm;
        public int Target, Workload, LastModelWorkload, Enabled, Hid, Game, Idle, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SmartOutput
    {
        public double Temp, Power, Clock, Load, Trend, Anomaly, Confidence, Predicted;
        public double RoundedAnomaly, RoundedConfidence, RoundedPredicted;
        public int TemperatureAvailable, Phase, Mode, Bias, Performance, Idle, Learn, Reserved;
    }

    private static readonly uint SmartStateSize = (uint)Marshal.SizeOf<SmartState>();
    private static readonly uint SmartInputSize = (uint)Marshal.SizeOf<SmartInput>();
    private static readonly uint SmartOutputSize = (uint)Marshal.SizeOf<SmartOutput>();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_tick(ref SmartState state, ref SmartInput input,
        out SmartOutput output, uint stateSize, uint inputSize, uint outputSize,
        [MarshalAs(UnmanagedType.LPWStr)] string? blocker, int blockerLength);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_adjust_target(int baseRpm, int enabled, int bias, double anomaly, int maximum);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_game_phase(int game, double load, double power, double clock);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_anomaly(ref SmartInput input, int temp, int power, int load,
        [MarshalAs(UnmanagedType.LPWStr)] string? blocker, int blockerLength);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_confidence(ref SmartBaseline baseline, long now, int hid, int temp, int power);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_confidence_telemetry(double sample, int hid, int temp, int power, int fresh);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_confidence_stability(double value, int workload, int samples);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_trend(double delta, double seconds);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_predict(double temp, double power, double load, double trend, ref SmartBaseline baseline);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_direction(double trend);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_action(double anomaly, int bias, int hid, int temp,
        double rpm, int target, int phase, int last, long lastTicks, long now);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_log_due(
        [MarshalAs(UnmanagedType.LPWStr)] string? action, int actionLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? last, int lastLength, long lastTicks, long now);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_baseline_eligible(int samples, long updated, long now);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_smart_learn(ref SmartBaseline current, int present,
        ref SmartBaseline sample, out SmartBaseline result);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_smart_model_update(ref SmartBaseline global, ref SmartBaseline workload,
        int workloadPresent, ref SmartBaseline sample);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_sanitize(ref SmartBaseline baseline, int workload, int present, long now);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_workload_key([MarshalAs(UnmanagedType.LPWStr)] string? key, int length);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_average_rpm([In] int[]? values, int length);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_smart_ewma(double current, double next, double alpha);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_blocker([MarshalAs(UnmanagedType.LPWStr)] string? blocker,
        int length, out double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_persist_due(int dirty, long failure, long last,
        int workload, long now, int force);

    internal static SmartBaseline SmartBaselineOf(AiSmartWorkloadBaseline? value) => value is null ? default : new()
    {
        Temp = value.AvgTempC, Power = value.AvgPowerW, Load = value.AvgLoadPercent,
        Rpm = value.AvgRpm, Clock = value.AvgClockMHz, Updated = value.UpdatedUtc.Ticks, Samples = value.Samples
    };

    internal static SmartBaseline SmartBaselineOf(AiSmartRuntimeModel value) => new()
    {
        Temp = value.AvgTempC, Power = value.AvgPowerW, Load = value.AvgLoadPercent,
        Rpm = value.AvgRpm, Clock = value.AvgClockMHz, Updated = value.UpdatedUtc.Ticks, Samples = value.Samples
    };

    private static SmartBaseline SmartSample(double temp, double power, double load, double rpm, double clock, DateTime now) => new()
    {
        Temp = temp, Power = power, Load = load, Rpm = rpm, Clock = clock, Updated = now.Ticks
    };

    private static AiSmartWorkloadBaseline SmartRecord(SmartBaseline value, DateTime updated) =>
        new(value.Samples, value.Temp, value.Power, value.Load, value.Rpm, value.Clock, updated);

    internal static AiSmartRuntimeModel SmartModelRecord(SmartBaseline value, AiSmartRuntimeModel model, DateTime updated) =>
        model with { Samples = value.Samples, AvgTempC = value.Temp, AvgPowerW = value.Power,
            AvgLoadPercent = value.Load, AvgRpm = value.Rpm, AvgClockMHz = value.Clock, UpdatedUtc = updated };

    internal static SmartOutput SmartTick(ref SmartState state, ref SmartInput input, string? blocker)
    {
        RequireRuntimePolicy();
        if (spanky_ai_smart_tick(ref state, ref input, out SmartOutput result,
                SmartStateSize, SmartInputSize, SmartOutputSize, blocker, blocker?.Length ?? 0) != 0)
            throw new InvalidOperationException("NativeCore Smart runtime ABI unavailable; no fan advisory issued.");
        return result;
    }

    internal static int SmartAdjustTarget(int baseRpm, AiSmartRuntimeDecision decision, int maximum)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_adjust_target(baseRpm, decision.Enabled ? 1 : 0, decision.FanRpmBias, decision.AnomalyScore, maximum);
    }

    internal static string SmartPhaseText(int phase) => phase switch
    {
        0 => "None", 1 => "Loading/Heavy", 2 => "Gameplay", 3 => "Menu/AFK", 4 => "Light", 5 => "Detected",
        _ => throw new InvalidOperationException("Invalid NativeCore Smart phase.")
    };
    private static int SmartPhaseCode(string? phase) => phase switch
    {
        "None" => 0, "Loading/Heavy" => 1, "Gameplay" => 2, "Menu/AFK" => 3, "Light" => 4, "Detected" => 5, _ => -1
    };
    internal static string SmartModeText(int mode) => mode switch
    {
        0 => "OFF", 1 => "SensorFallback", 2 => "Performance", 3 => "Idle", 4 => "Watch",
        5 => "BackgroundEfficient", 6 => "Adaptive", _ => throw new InvalidOperationException("Invalid NativeCore Smart mode.")
    };

    internal static string SmartGamePhase(bool game, double load, double power, double clock)
    {
        RequireRuntimePolicy();
        return SmartPhaseText(spanky_ai_smart_game_phase(game ? 1 : 0, load, power, clock));
    }

    internal static double SmartAnomaly(double temp, double power, double load, double rpm, int target, bool hid,
        string? blocker, AiSmartWorkloadBaseline baseline, bool temperatureAvailable, bool powerAvailable, bool loadAvailable)
    {
        RequireRuntimePolicy();
        var input = new SmartInput { Baseline = SmartBaselineOf(baseline), Temp = temp, Power = power,
            Load = load, Rpm = rpm, Target = target, Hid = hid ? 1 : 0 };
        return spanky_ai_smart_anomaly(ref input, temperatureAvailable ? 1 : 0, powerAvailable ? 1 : 0,
            loadAvailable ? 1 : 0, blocker, blocker?.Length ?? 0);
    }

    internal static double SmartConfidence(bool hid, bool temp, bool power, AiSmartWorkloadBaseline baseline, DateTime now)
    {
        RequireRuntimePolicy();
        var value = SmartBaselineOf(baseline);
        return spanky_ai_smart_confidence(ref value, now.Ticks, hid ? 1 : 0, temp ? 1 : 0, power ? 1 : 0);
    }
    internal static double SmartConfidenceTelemetry(double sample, bool hid, bool temp, bool power, bool fresh)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_confidence_telemetry(sample, hid ? 1 : 0, temp ? 1 : 0, power ? 1 : 0, fresh ? 1 : 0);
    }
    internal static double SmartConfidenceStability(double value, AiWorkloadClass workload, int samples)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_confidence_stability(value, (int)workload, samples);
    }
    internal static double SmartTrend(double delta, double seconds)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_trend(delta, seconds);
    }
    internal static double SmartPredict(double temp, double power, double load, double trend, AiSmartWorkloadBaseline baseline)
    {
        RequireRuntimePolicy();
        var value = SmartBaselineOf(baseline);
        return spanky_ai_smart_predict(temp, power, load, trend, ref value);
    }
    internal static string SmartDirection(double trend)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_direction(trend) switch
        {
            1 => "teplota rychle roste", 2 => "teplota roste", 3 => "teplota klesá", 0 => "teplota je stabilní",
            _ => throw new InvalidOperationException("Invalid NativeCore Smart direction.")
        };
    }

    private static int SmartActionCode(string? action) => action switch
    {
        "HID reconnect/watch" => 1, "CPU telemetry fallback" => 2, "fan feedback unavailable" => 3,
        "fan target self-heal" => 4, "thermal anomaly protection" => 5, "HID telemetry restored" => 6,
        "CPU telemetry restored" => 7, "fan feedback restored" => 8, "predictive fan preboost" => 9,
        "game load preboost" => 10, _ => 0
    };
    internal static string? SmartAction(double anomaly, int bias, bool hid, bool temp, double rpm,
        int target, string phase, string last, DateTime lastTime, DateTime now)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_action(anomaly, bias, hid ? 1 : 0, temp ? 1 : 0, rpm, target,
            SmartPhaseCode(phase), SmartActionCode(last), lastTime.Ticks, now.Ticks) switch
        {
            0 => null, 1 => "HID reconnect/watch", 2 => "CPU telemetry fallback", 3 => "fan feedback unavailable",
            4 => "fan target self-heal", 5 => "thermal anomaly protection", 6 => "HID telemetry restored",
            7 => "CPU telemetry restored", 8 => "fan feedback restored", 9 => "predictive fan preboost",
            10 => "game load preboost", _ => throw new InvalidOperationException("Invalid NativeCore Smart action.")
        };
    }
    internal static bool SmartLogDue(string? action, string? last, DateTime lastTime, DateTime now)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_log_due(action, action?.Length ?? 0, last, last?.Length ?? 0, lastTime.Ticks, now.Ticks) != 0;
    }
    internal static bool SmartBaselineEligible(int samples, DateTime updated, DateTime now)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_baseline_eligible(samples, updated.Ticks, now.Ticks) != 0;
    }
    internal static AiSmartWorkloadBaseline SmartLearn(AiSmartWorkloadBaseline? current, double temp, double power,
        double load, double rpm, double clock, DateTime now)
    {
        RequireRuntimePolicy();
        var value = SmartBaselineOf(current);
        var sample = SmartSample(temp, power, load, rpm, clock, now);
        spanky_ai_smart_learn(ref value, current is null ? 0 : 1, ref sample, out SmartBaseline learned);
        return SmartRecord(learned, now);
    }
    internal static void SmartUpdateModel(ref SmartBaseline global, ref SmartBaseline workload, bool workloadPresent,
        double temp, double power, double load, double rpm, double clock, DateTime now)
    {
        RequireRuntimePolicy();
        var sample = SmartSample(temp, power, load, rpm, clock, now);
        spanky_ai_smart_model_update(ref global, ref workload, workloadPresent ? 1 : 0, ref sample);
    }
    internal static AiSmartWorkloadBaseline SmartLearnedRecord(SmartBaseline value, DateTime now) => SmartRecord(value, now);

    internal static bool SmartSanitize(ref SmartBaseline value, bool workload, bool present, DateTime now)
    {
        RequireRuntimePolicy();
        int result = spanky_ai_smart_sanitize(ref value, workload ? 1 : 0, present ? 1 : 0, now.Ticks);
        if (result == -3) throw new ArgumentOutOfRangeException("value", "The added or subtracted value results in an un-representable DateTime.");
        if (result < 0) throw new InvalidOperationException("NativeCore Smart model validation failed.");
        return result == 1;
    }
    internal static AiWorkloadClass SmartWorkloadKey(string? key)
    {
        RequireRuntimePolicy();
        return (AiWorkloadClass)spanky_ai_smart_workload_key(key, key?.Length ?? 0);
    }
    internal static double SmartAverageRpm(int[]? values)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_average_rpm(values, values?.Length ?? 0);
    }
    internal static double SmartEwma(double current, double next, double alpha)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_ewma(current, next, alpha);
    }
    internal static bool SmartBlocker(string? blocker, out double value)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_blocker(blocker, blocker?.Length ?? 0, out value) == 1;
    }
    internal static bool SmartPersistDue(bool dirty, DateTime failure, DateTime last, AiWorkloadClass workload, DateTime now, bool force)
    {
        RequireRuntimePolicy();
        return spanky_ai_smart_persist_due(dirty ? 1 : 0, failure.Ticks, last.Ticks, (int)workload, now.Ticks, force ? 1 : 0) != 0;
    }
}
