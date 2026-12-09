using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };

    public static string CurrentVersion
    {
        get
        {
            var v = typeof(AppUpdateService).Assembly.GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public static string GetSource()
    {
        try
        {
            if (File.Exists(SourceFile))
            {
                string configured = File.ReadAllText(SourceFile).Trim();
                if (!string.IsNullOrWhiteSpace(configured)) return configured;
            }
            return File.Exists(LocalBridgeManifestPath)
                ? new Uri(LocalBridgeManifestPath).AbsoluteUri
                : string.Empty;
        }
        catch { return string.Empty; }
    }

    public static async Task<AppUpdateCheck> CheckAsync(CancellationToken token = default)
    {
        string source = GetSource();
        if (string.IsNullOrWhiteSpace(source))
            return await CheckOfficialGithubAsync(token).ConfigureAwait(false);
        if (IsLocalBridgeSource(source))
            return await CheckOfficialGithubAsync(token).ConfigureAwait(false);
        try
        {
            string json = source.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
                ? await File.ReadAllTextAsync(new Uri(source).LocalPath, token).ConfigureAwait(false)
                : await Client.GetStringAsync(source, token).ConfigureAwait(false);
            var manifest = JsonSerializer.Deserialize(json, OptimizerJsonContext.Default.AppUpdateManifest);
            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version) || string.IsNullOrWhiteSpace(manifest.Url))
                throw new InvalidDataException("Update manifest neobsahuje Version/Url.");
            if (IsLocalBridgeSource(source))
            {
                if (!IsLocalBridgeManifest(manifest))
                    throw new InvalidDataException("Lokální update bridge manifest není důvěryhodný.");
            }
            else
            {
                VerifyManifestSignature(manifest);
            }
            if (!Version.TryParse(manifest.Version, out var remote) ||
                !Version.TryParse(CurrentVersion, out var local))
                throw new InvalidDataException("Update manifest obsahuje neplatné číslo verze.");
            bool available = IsNewerVersion(manifest.Version, CurrentVersion);
            return new(true, available, CurrentVersion, manifest,
                available ? $"Dostupná verze {RuntimeVersionInfo.PublicVersion(manifest.Version)}." : "Používáš aktuální verzi.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(true, false, CurrentVersion, null, "Kontrola aktualizace byla zrušena.");
        }
        catch (Exception ex)
        {
            LogService.Error("update", "Update check failed", ex);
            return new(true, false, CurrentVersion, null, "Kontrola aktualizace selhala: " + ex.Message);
        }
    }
}
