using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{

    public static async Task<DriverReleaseInfo?> CheckExostenzaAsyncPhase(CancellationToken token, string cacheKey, DriverReleaseInfo? release)
    {
        try
        {
            string html = await Http.GetStringAsync(ExostenzaThreadUrl, token);
            var vm = ExostenzaLatestRegex().Match(html);
            if (!vm.Success) vm = ExostenzaFallbackRegex().Match(html);
            string version = vm.Success ? vm.Groups["ver"].Value : "?";
            var pm = ExostenzaDownloadLinkRegex().Match(html);
            string details = pm.Success ? MakeAbsoluteGuru3d(pm.Groups["href"].Value) : ExostenzaThreadUrl;
            release = new DriverReleaseInfo("Exostenza Edition", version, string.Empty, details, true,
                "Community de-bloated NVIDIA package z Guru3D. Není podporovaný NVIDIA.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            // Guru3D sits behind a CDN that blocks visits transiently. A blocked
            // page is an unavailable third-party source, not an application
            // failure, and the cache keeps the next start from hammering it.
            LogService.Info("drivers", $"EXOSTENZA_SOURCE_UNAVAILABLE {ex.Message}");
            release = null;
        }
        catch (OperationCanceledException ex)
        {
            // HttpClient signals its own timeout this way; the thread is just as
            // unavailable then, and the wait must not be repeated per navigation.
            LogService.Info("drivers", $"EXOSTENZA_SOURCE_TIMEOUT {ex.Message}");
            release = null;
        }
        return DriverReleaseCacheService.Set(cacheKey, release);
    }
}
