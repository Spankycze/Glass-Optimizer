using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShellHealthService
{

    public static async Task<IReadOnlyList<ShellStartupCost>> MeasureKnownProfileCostsAsyncPhase(CancellationToken token, string? text, bool inProcess)
    {
        if (text is null)
        {
            string exe = File.Exists(@"C:\Program Files\PowerShell\7\pwsh.exe")
                ? @"C:\Program Files\PowerShell\7\pwsh.exe" : "pwsh.exe";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(BatchedProfileProbeScript));
            // Process initialization can briefly run synchronously: keep it off the UI thread.
            var run = await Task.Run(() => ProcessRunner.RunAsync(
                exe, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
                TimeSpan.FromSeconds(45), token), token).ConfigureAwait(false);
            if (run.Success) text = run.StdOut;
        }

        var readings = new double?[ProfileProbeNames.Length];
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (string line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.Trim().Split('|');
                if (fields.Length != 3 || fields[0] != "SPANKY_PROFILE_PROBE" ||
                    !int.TryParse(fields[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int i) || i < 0 || i >= readings.Length) continue;
                if (double.TryParse(fields[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double ms) &&
                    double.IsFinite(ms) && ms >= 0)
                    readings[i] = ms;
            }
        }
        var results = ProfileProbeNames.Select((name, i) =>
            new ShellStartupCost(name, readings[i] ?? 0, readings[i].HasValue)).ToArray();
        LogService.Info("performance", "SHELL_PROFILE_BATCH_PROBE source=" +
            (inProcess ? "inprocess" : "pwsh") + " processStarts=" + (inProcess ? 0 : 1) +
            " probes=" + results.Length + " available=" + results.Count(x => x.Available));
        return results;
    }
}
