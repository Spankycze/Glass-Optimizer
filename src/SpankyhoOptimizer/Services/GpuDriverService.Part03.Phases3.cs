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

    public static async Task<DriverReleaseInfo?> CheckOfficialAsyncPhase(GpuDriverInfo gpu, CancellationToken token = default)
    {
        string cacheKey = "official:" + gpu.Vendor + ":" + gpu.Name;
        if (DriverReleaseCacheService.TryGet(cacheKey, out var cached)) return cached;
        if (!gpu.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase)) return DriverReleaseCacheService.Set(cacheKey, null);
        if (!gpu.Name.Contains("RTX 3060 Ti", StringComparison.OrdinalIgnoreCase)) return null;
        const string url = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=112&pfid=895&osID=57&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1";
        using var response = await Http.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        // The NVIDIA toolkit answers a lookup it cannot serve by omitting IDS, by
        // setting it to null, or by returning an empty array, and it can rename a
        // field without changing the status code. GetProperty("IDS")[0] threw
        // InvalidOperationException / IndexOutOfRangeException for those shapes, which
        // the driver center then shows the user verbatim as a framework message,
        // instead of the "automatická kontrola není dostupná" answer this method
        // already returns for an unsupported model. Absent or unusable data now
        // keeps that contract; nothing is cached, so a later retry can succeed.
        if (!doc.RootElement.TryGetProperty("IDS", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0 ||
            ids[0].ValueKind != JsonValueKind.Object ||
            !ids[0].TryGetProperty("downloadInfo", out JsonElement info) ||
            info.ValueKind != JsonValueKind.Object ||
            !info.TryGetProperty("Version", out JsonElement versionElement) ||
            versionElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(versionElement.GetString()) ||
            !info.TryGetProperty("DownloadURL", out JsonElement downloadElement) ||
            downloadElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(downloadElement.GetString()))
            return null;
        string version = versionElement.GetString()!;
        string download = downloadElement.GetString()!;
        return DriverReleaseCacheService.Set(cacheKey, new DriverReleaseInfo("NVIDIA Official", version, download, NvidiaDriversUrl, false, "Game Ready DCH WHQL"));
    }
}

