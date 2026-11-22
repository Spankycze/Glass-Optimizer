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
    // One validation contract for A/pre-stop, B/stopped helper and
    // A2/restored service. Even finite-but-absurd RAM values must never
    // overflow the persisted MiB sums or poison durable ownership.
    private static bool IsTrustedResourceSample(double cpuPercent, double freeRamGiB) =>
        double.IsFinite(cpuPercent) && cpuPercent is >= 0 and <= 100 &&
        double.IsFinite(freeRamGiB) && freeRamGiB is > 0 and <= 1_048_576 &&
        double.IsFinite(freeRamGiB * 1024);

    // The third persisted B sample already exhausts the bounded evidence
    // budget. If its companion auxiliary verdict was repaired away, finish
    // as inconclusive rather than generating a fourth invalid owner sample.
    private static bool MissingCompletedVerdict(int samples, bool hasRecentVerdict) =>
        samples >= 3 && !hasRecentVerdict;

    private static bool IsServiceActuallyStopped(string id)
    {
        try
        {
            using var helper = new ServiceController(id);
            return AiThirdPartyIdlePolicy.MaySampleStoppedHelper(helper.Status);
        }
        catch (Exception ex) when (ex is InvalidOperationException or
                                  System.ComponentModel.Win32Exception)
        {
            return false; // Unknown native state is never valid B evidence.
        }
    }
}
