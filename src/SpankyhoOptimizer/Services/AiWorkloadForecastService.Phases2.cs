using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiWorkloadForecastService
{

    public (int LearnedHours, int BusyHours, int QuietHours, double AvgActivity) GetStatisticsPhase()
    {
        if (_statistics is { } cached) return cached;
        if (_native is not null)
        {
            if (RustNativeCore.TryAiWorkloadForecastStatistics(_native, out var statistics))
            {
                _statistics = statistics;
                return statistics;
            }
            UseManagedFallback();
        }

        int learned = 0, busy = 0, quiet = 0;
        double totalActivity = 0;
        int activityCount = 0;

        for (int b = 0; b < Buckets; b++)
        {
            if (_count[b] >= MinSamples)
            {
                learned++;
                double activity = Math.Max(_active[b], _game[b]);
                totalActivity += activity;
                activityCount++;

                if (activity >= BusyThreshold)
                    busy++;
                else if (activity < 0.3)
                    quiet++;
            }
        }

        double avgActivity = activityCount > 0 ? totalActivity / activityCount : 0;
        _statistics = (learned, busy, quiet, avgActivity);
        return _statistics.Value;
    }
}

