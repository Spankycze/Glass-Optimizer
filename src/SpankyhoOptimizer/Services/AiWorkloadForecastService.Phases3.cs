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

    internal static string RunFunctionalSmokePhase()
    {
        var f = new AiWorkloadForecastService(null);
        var evening = new DateTime(2026, 10, 26, 20, 0, 0, DateTimeKind.Local); // Monday 20:00
        if (f.ExpectsActivitySoon(evening))
            throw new InvalidOperationException("Forecast deferred work without learned evidence.");
        for (int i = 0; i < MinSamples - 1; i++) f.Add(evening, true, true);
        if (f.ExpectsActivitySoon(evening))
            throw new InvalidOperationException("Forecast trusted a bucket below the sample minimum.");
        f.Add(evening, true, true);
        if (!f.ExpectsActivitySoon(evening) || !f.ExpectsActivitySoon(evening.AddHours(-1)))
            throw new InvalidOperationException("Forecast did not learn a busy hour.");
        var night = evening.AddHours(7); // Tuesday 03:00
        for (int i = 0; i < MinSamples; i++) f.Add(night, false, false);
        if (f.ExpectsActivitySoon(night))
            throw new InvalidOperationException("Forecast treated a quiet hour as busy.");
        for (int i = 0; i < 200; i++) f.Add(evening, false, false);
        if (f.ExpectsActivitySoon(evening))
            throw new InvalidOperationException("Forecast did not adapt to changed habits.");

        // Test statistics
        var stats = f.GetStatistics();
        if (stats.LearnedHours < 2 || stats.QuietHours < 1)
            throw new InvalidOperationException("Forecast statistics are incorrect.");

        int learnedBefore = stats.LearnedHours;
        var newHour = evening.AddDays(2).AddHours(1);
        f.Add(newHour, false, false);
        if (f.GetStatistics().LearnedHours != learnedBefore)
            throw new InvalidOperationException("Forecast statistics changed below the sample minimum.");
        for (int i = 1; i < MinSamples; i++) f.Add(newHour, false, false);
        if (f.GetStatistics().LearnedHours != learnedBefore + 1)
            throw new InvalidOperationException("Forecast statistics cache was not invalidated by learning.");

        return "AI_WORKLOAD_FORECAST_SMOKE_OK busyLearned=true quietLearned=true adapts=true unknownNeverDefers=true statistics=true cacheInvalidates=true";
    }
}

