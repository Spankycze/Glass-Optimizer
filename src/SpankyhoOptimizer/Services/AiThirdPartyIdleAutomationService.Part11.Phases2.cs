using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private static bool HasValidOwnerTelemetryPhase(Owner o, DateTime nowUtc)
    {
        return o.FeedbackSamples is >= 0 and <= 3 &&
            double.IsFinite(o.SumCpuPercent) && o.SumCpuPercent >= 0 &&
            double.IsFinite(o.SumRamMiB) && o.SumRamMiB >= 0 &&
            (!o.BaselineCpuPercent.HasValue ||
                (double.IsFinite(o.BaselineCpuPercent.Value) &&
                 o.BaselineCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.BaselineRamMiB.HasValue ||
                (double.IsFinite(o.BaselineRamMiB.Value) &&
                 o.BaselineRamMiB.Value > 0)) &&
            (!o.MinCpuPercent.HasValue ||
                (double.IsFinite(o.MinCpuPercent.Value) &&
                 o.MinCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.MaxCpuPercent.HasValue ||
                (double.IsFinite(o.MaxCpuPercent.Value) &&
                 o.MaxCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.MinRamMiB.HasValue ||
                (double.IsFinite(o.MinRamMiB.Value) && o.MinRamMiB.Value > 0)) &&
            (!o.MaxRamMiB.HasValue ||
                (double.IsFinite(o.MaxRamMiB.Value) && o.MaxRamMiB.Value > 0)) &&
            (o.LastFeedbackSampleUtc == default ||
                (o.LastFeedbackSampleUtc.Kind == DateTimeKind.Utc &&
                 o.LastFeedbackSampleUtc >= o.AppliedUtc &&
                 o.LastFeedbackSampleUtc <= nowUtc.AddMinutes(5))) &&
            (o.FeedbackSamples == 0 || !o.Pending);
    }
}
