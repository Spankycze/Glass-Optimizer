using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record AppUpdateManifest(string Version, string Url, string Sha256, string? Changelog, string? Signature = null, string? SignatureAlgorithm = null);
public sealed record AppUpdateCheck(bool Configured, bool Available, string CurrentVersion, AppUpdateManifest? Manifest, string Message);
internal sealed record GithubReleaseCache(DateTimeOffset FetchedUtc, AppUpdateManifest Manifest);
public sealed record AppUpdateDownloadProgress(long Received, long? Total)
{
    public int Percent => Total.GetValueOrDefault() > 0
        ? (int)Math.Clamp(Received * 100L / Total!.Value, 0, 100)
        : -1;
}

public static partial class AppUpdateService
{
    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Sha256HexRegex();
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(10) };
    private const string GithubApiUrl = "https://api.github.com/repos/Spankycze/Glass-Optimizer/releases/latest";
    private const string GithubInstallerName = "Glass_Optimizer_Setup_Compact.exe";
    // GitHub counts every unauthenticated API call against a per-address budget
    // that this machine shares with its own tooling. When it is spent, the newest
    // release verified earlier must still be offered instead of losing it.
    private static string GithubReleaseCachePath => Path.Combine(LogService.Root, "github-release-cache.json");
    private static readonly TimeSpan GithubReleaseCacheMaxAge = TimeSpan.FromDays(30);
    private static string SourceFile => Path.Combine(LogService.Root, "update-source.txt");
    private static string UpdatesRoot => Path.Combine(LogService.Root, "updates");
    private static string LocalBridgeManifestPath => Path.Combine(LogService.Root, "local-update-manifest.json");
    private static string LocalBridgeRoot => Path.Combine(LogService.Root, "release-bridge");
    private const string UpdatePublicKey = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAvOufTXMQhxrnoft4U+ocIhAx6QtKmSTr/+Gt16PTN3u+ErKqBu3zbrPfczix3eofG4rya1NkajeNHN95AuNhihUZ9Ei1eLn3wRQL7ys8iY5GcvUmp5R8GFF2Q779ZnE+X6nZZq+UTv+EHLL8l7zEZz+xNCO51VH3ks7XZJIo3gu+HAtjzWhXKb5zcRk+WgYcfR5y/Amo+xC4ZG1+PExZDdOWqZUxoi3soAo5yro8cMOfdSgoLkeHOhidC512HG1pMhmxi3Yyre0cgO6LjyLTq2wbD+Zx/b+ZEVQnlwPuRIL24VMW/Z+/zcltQGv1t/ltFV8Aze6jEMaranlMZ5RTmO7FAa+MBCiYY5hmZzFWaAOrxWkRxCmnFxjm/xBbhYl7f2MPtiiQmS351I2VZea/wimM0LVcgQucc1E3SDwOvoeTy9zLNaW0WQN149FLiBCGLand1BN/KJXwcqKIB+DNE15R+dVq60Gdjt8j0LGWxEMCqZV4XtFsqkE6l5aASiIRAgMBAAE=";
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

    public static async Task<AppUpdateCheck> CheckOfficialGithubAsync(CancellationToken token = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GithubApiUrl);
            request.Headers.UserAgent.ParseAdd("Glass-Optimizer-Updater/1.0");
            using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using JsonDocument release = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            JsonElement root = release.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("tag_name", out JsonElement tagEl) ||
                tagEl.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("GitHub release neobsahuje platný tag_name.");
            string tag = tagEl.GetString() ?? string.Empty;
            string version = tag.TrimStart('v', 'V');
            if (!Version.TryParse(version, out _)) throw new InvalidDataException("GitHub release má neplatnou verzi.");

            string? installerUrl = null;
            string? sha256 = null;
            if (!root.TryGetProperty("assets", out JsonElement assetsEl) ||
                assetsEl.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("GitHub release neobsahuje seznam assets.");
            foreach (JsonElement asset in assetsEl.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                string name = asset.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString() ?? string.Empty
                    : string.Empty;
                string url = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String
                    ? urlEl.GetString() ?? string.Empty
                    : string.Empty;
                if (name.Equals(GithubInstallerName, StringComparison.OrdinalIgnoreCase))
                {
                    installerUrl = url;
                    if (asset.TryGetProperty("digest", out JsonElement digest) &&
                        digest.ValueKind == JsonValueKind.String)
                    {
                        string value = digest.GetString() ?? string.Empty;
                        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                            sha256 = value["sha256:".Length..];
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(installerUrl) || string.IsNullOrWhiteSpace(sha256) ||
                !InstallerUrlIsOfficial(installerUrl))
                throw new InvalidDataException("GitHub release neobsahuje installer s SHA-256 digestem.");

            var manifest = new AppUpdateManifest(
                version,
                installerUrl,
                sha256,
                root.TryGetProperty("body", out JsonElement body) ? body.GetString() : null,
                installerUrl,
                "GITHUB-ASSET-SHA256");
            SaveGithubReleaseCache(manifest);
            bool available = IsNewerVersion(manifest.Version, CurrentVersion);
            return new(true, available, CurrentVersion, manifest,
                available ? $"Dostupná oficiální verze {RuntimeVersionInfo.PublicVersion(version)} z GitHubu." : "Používáš aktuální verzi.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing the window is not a failed update check; reporting it as
            // one used to put a bogus error into the log on every shutdown.
            return new(false, false, CurrentVersion, null, "Kontrola aktualizace byla zrušena.");
        }
        catch (Exception ex)
        {
            // Only an unreachable GitHub may be answered from the cache. A
            // response this code cannot read must stay an error, or a changed
            // release contract would hide behind a stale answer for weeks.
            AppUpdateCheck? cached = IsTransportFailure(ex) ? TryGithubReleaseCheckFromCache() : null;
            if (cached != null)
            {
                LogService.Info("update", $"GITHUB_RELEASE_CHECK_FALLBACK_CACHE reason={ex.GetType().Name}");
                return cached;
            }
            LogService.Error("update", "GitHub update check failed", ex);
            return new(false, false, CurrentVersion, null, "Kontrola GitHub aktualizace selhala: " + ex.Message);
        }
    }

    private static bool IsTransportFailure(Exception ex) =>
        ex is HttpRequestException or TimeoutException or OperationCanceledException
            or System.Net.Sockets.SocketException;

    private static void SaveGithubReleaseCache(AppUpdateManifest manifest) =>
        WriteGithubReleaseCache(new GithubReleaseCache(DateTimeOffset.UtcNow, manifest));

    private static void WriteGithubReleaseCache(GithubReleaseCache cache)
    {
        try
        {
            AtomicFileService.WriteText(GithubReleaseCachePath,
                JsonSerializer.Serialize(cache, OptimizerJsonContext.Default.GithubReleaseCache));
        }
        catch (Exception ex)
        {
            // The live answer is already in hand; losing the offline copy may
            // hurt a later run but must never invalidate this one.
            LogService.Error("update", "GitHub release cache save failed", ex);
        }
    }

    internal static AppUpdateCheck? TryGithubReleaseCheckFromCache()
    {
        try
        {
            GithubReleaseCache cache = SelfHealingJsonService.ReadOrDefault(
                GithubReleaseCachePath, static () => null!,
                OptimizerJsonContext.Default.GithubReleaseCache, "update");
            if (cache?.Manifest == null) return null;
            TimeSpan age = DateTimeOffset.UtcNow - cache.FetchedUtc;
            if (age < TimeSpan.Zero || age > GithubReleaseCacheMaxAge) return null;
            AppUpdateManifest manifest = cache.Manifest;
            // Re-run the whole official-release binding, not just the shape of the
            // file: a cached manifest is only as good as the rule that accepted it.
            if (!IsGithubManifest(manifest) || !Version.TryParse(manifest.Version, out _)) return null;
            bool available = IsNewerVersion(manifest.Version, CurrentVersion);
            LogService.Info("update",
                $"GITHUB_RELEASE_CACHE_USED ageMinutes={(int)Math.Round(age.TotalMinutes)} version={manifest.Version} available={available}");
            return new(true, available, CurrentVersion, manifest,
                available ? $"Dostupná oficiální verze {RuntimeVersionInfo.PublicVersion(manifest.Version)} z GitHubu." : "Používáš aktuální verzi.");
        }
        catch (Exception ex)
        {
            LogService.Error("update", "GitHub release cache check failed", ex);
            return null;
        }
    }

    public static string SerializePopupManifest(AppUpdateManifest manifest) =>
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(manifest, OptimizerJsonContext.Default.AppUpdateManifest));

    public static AppUpdateManifest DeserializePopupManifest(string encoded)
    {
        byte[] payload = Convert.FromBase64String(encoded);
        AppUpdateManifest manifest = JsonSerializer.Deserialize(payload, OptimizerJsonContext.Default.AppUpdateManifest)
            ?? throw new InvalidDataException("Automatic update manifest is empty.");
        if (!IsGithubManifest(manifest))
            throw new InvalidDataException("Automatic update manifest is not an official GitHub release.");
        VerifyManifestSignature(manifest);
        return manifest;
    }
    internal static bool IsNewerVersion(string? remoteVersion, string? installedVersion) =>
        RustNativeCore.TryUpdateIsNewerVersion(remoteVersion, installedVersion, out bool nativeNewer)
            ? nativeNewer
            : Version.TryParse(remoteVersion, out var remote) &&
              Version.TryParse(installedVersion, out var installed) && remote > installed;

    private static bool InstallerUrlIsOfficial(string installerUrl)
    {
        if (RustNativeCore.TryReadInstallerUrlIsOfficial(installerUrl, out bool official)) return official;
        return installerUrl.StartsWith("https://github.com/Spankycze/Glass-Optimizer/releases/download/",
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLocalBridgeSource(string source)
    {
        try
        {
            if (!source.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return false;
            string path = Path.GetFullPath(new Uri(source).LocalPath);
            return string.Equals(path, Path.GetFullPath(LocalBridgeManifestPath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool IsLocalBridgeManifest(AppUpdateManifest manifest)
    {
        try
        {
            if (!string.Equals(manifest.SignatureAlgorithm, "LOCAL-SHA256", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!manifest.Url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                return false;

            string path = Path.GetFullPath(new Uri(manifest.Url).LocalPath);
            string root = Path.GetFullPath(LocalBridgeRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }
        catch { return false; }
    }

    internal static void VerifyManifestSignature(AppUpdateManifest manifest)
    {
        if (string.Equals(manifest.SignatureAlgorithm, "GITHUB-ASSET-SHA256", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsGithubManifest(manifest))
                throw new InvalidDataException("GitHub update manifest nemá platný SHA-256 digest installeru.");
            return;
        }
        if (!string.Equals(manifest.SignatureAlgorithm, "RSA-PSS-SHA256", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(manifest.Signature))
            throw new InvalidDataException("Update manifest nemá platný kryptografický podpis.");

        string payload = string.Join("\n", new[]
        {
            manifest.Version.Trim(), manifest.Url.Trim(), manifest.Sha256.Trim().ToUpperInvariant(), manifest.Changelog ?? string.Empty
        });
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdatePublicKey), out _);
        bool ok = rsa.VerifyData(Encoding.UTF8.GetBytes(payload), Convert.FromBase64String(manifest.Signature),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        if (!ok) throw new InvalidDataException("Kryptografický podpis update manifestu nesouhlasí.");
    }

    public static Task<string> DownloadAsync(AppUpdateManifest manifest, CancellationToken token = default) =>
        DownloadAsync(manifest, null, token);

    public static async Task<string> DownloadAsync(
        AppUpdateManifest manifest,
        IProgress<AppUpdateDownloadProgress>? progress,
        CancellationToken token = default)
    {
        if (!IsLocalBridgeManifest(manifest) && !IsGithubManifest(manifest))
            VerifyManifestSignature(manifest);
        if (string.IsNullOrWhiteSpace(manifest.Sha256)) throw new InvalidDataException("Update manifest neobsahuje povinný SHA-256 hash.");
        // Validate the filename before touching the update cache at all.
        // DownloadAsync can be called independently of CheckAsync.
        string path = InstallerDownloadPath(manifest.Version);
        Directory.CreateDirectory(UpdatesRoot);
        PruneDownloads();
        string part = path + ".part";
        try
        {
            if (File.Exists(part)) File.Delete(part);
            string sha;
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var opened = await OpenDownloadStreamAsync(manifest.Url, token).ConfigureAwait(false);
                await using (Stream input = opened.Stream)
                await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    long? total = opened.Total;
                    long received = 0;
                    progress?.Report(new AppUpdateDownloadProgress(0, total));
                    byte[] buffer = new byte[131072];
                    while (true)
                    {
                        int read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
                        if (read == 0) break;
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                        received += read;
                        progress?.Report(new AppUpdateDownloadProgress(received, total));
                    }
                    await output.FlushAsync(token).ConfigureAwait(false);
                    sha = Convert.ToHexString(hash.GetHashAndReset());
                }
            }

            if (!sha.Equals(manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 staženého installeru nesouhlasí s manifestem.");

            // Both input and output handles are closed before promoting .part on Windows.
            File.Move(part, path, true);
            PruneDownloads(path);
            return path;
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }
    }

    private static bool IsGithubManifest(AppUpdateManifest manifest) =>
        ManifestTextIsVerifiable(manifest) && HasOfficialGithubReleaseBinding(manifest);

    // The three text conjuncts of the checksum are the core's answer; how the
    // URL is built is a `Uri` question and stays here. A manifest whose text the
    // core cannot read whole is decided by the managed rules it was decided by
    // before, including a signature or algorithm the caller never filled in.
    private static bool ManifestTextIsVerifiable(AppUpdateManifest manifest)
    {
        string digest = manifest.Sha256 ?? string.Empty;
        if (RustNativeCore.TryReadGithubAssetManifestIsVerifiable(
                manifest.SignatureAlgorithm, manifest.Signature, digest, out bool native))
            return native;
        return string.Equals(manifest.SignatureAlgorithm, "GITHUB-ASSET-SHA256", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(manifest.Signature) &&
            Sha256HexRegex().IsMatch(digest);
    }

    private static bool HasOfficialGithubReleaseBinding(AppUpdateManifest manifest)
    {
        if (RustNativeCore.TryUpdateHasOfficialGithubBinding(
                manifest.Url,
                manifest.Signature,
                manifest.Version,
                GithubInstallerName,
                out bool nativeOfficial))
            return nativeOfficial;

        if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out Uri? installer) ||
            !string.Equals(installer.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !installer.IsDefaultPort ||
            !string.Equals(installer.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.Signature, manifest.Url, StringComparison.OrdinalIgnoreCase))
            return false;

        string[] installerParts = installer.AbsolutePath.Trim('/').Split('/');
        if (installerParts.Length != 6 ||
            !installerParts[0].Equals("Spankycze", StringComparison.OrdinalIgnoreCase) ||
            !installerParts[1].Equals("Glass-Optimizer", StringComparison.OrdinalIgnoreCase) ||
            !installerParts[2].Equals("releases", StringComparison.OrdinalIgnoreCase) ||
            !installerParts[3].Equals("download", StringComparison.OrdinalIgnoreCase) ||
            !installerParts[5].Equals(GithubInstallerName, StringComparison.OrdinalIgnoreCase))
            return false;

        return Version.TryParse(installerParts[4].TrimStart('v', 'V'), out Version? releaseVersion) &&
            Version.TryParse(manifest.Version, out Version? manifestVersion) &&
            releaseVersion.Equals(manifestVersion);
    }

    // Recheck the manifest version at the actual filesystem write boundary.
    // A caller may invoke DownloadAsync without going through CheckAsync.
    private static string InstallerDownloadPath(string version)
    {
        // Version.TryParse alone is not enough for a filename policy: do not
        // accept whitespace, path separators, or arbitrary manifest text.
        // Numeric dot-separated versions preserve the existing installer name.
        if (string.IsNullOrEmpty(version) || version.Length > 40 ||
            !Version.TryParse(version, out _) ||
            version.Any(ch => ch != '.' && (ch < '0' || ch > '9')))
            throw new InvalidDataException("Update manifest obsahuje neplatnou verzi instalátoru.");
        return Path.Combine(UpdatesRoot, $"Spankyho_Optimizer_{version.Replace('.', '_')}_Setup.exe");
    }

    internal static string RunDownloadPathSafetySmoke()
    {
        string good = InstallerDownloadPath("16.114.58");
        string expected = Path.Combine(UpdatesRoot, "Spankyho_Optimizer_16_114_58_Setup.exe");
        if (!string.Equals(good, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Valid update filename changed.");

        string[] invalid =
        {
            "../outside", @"..\\..\\outside", "16.114.58/../outside",
            "16.114.58.exe", "16..114", "", "16.114.58 ", "1.2.3.4.5"
        };
        foreach (string version in invalid)
        {
            bool rejected = false;
            try { _ = InstallerDownloadPath(version); }
            catch (InvalidDataException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException(
                    $"Unsafe update version was accepted: '{version}'.");
        }
        return "UPDATE_DOWNLOAD_PATH_SMOKE_OK accepted=1 rejected=8 writes=0";
    }

    // The cached release is what the updater falls back to when GitHub stops
    // answering, so both directions are proven here without any network call:
    // a newer official release is still offered and a doctored file never is.
    internal static string RunGithubReleaseCacheSmoke()
    {
        string? previous = File.Exists(GithubReleaseCachePath) ? File.ReadAllText(GithubReleaseCachePath) : null;
        try
        {
            static string OfficialUrl(string version) =>
                $"https://github.com/Spankycze/Glass-Optimizer/releases/download/v{version}/{GithubInstallerName}";
            static AppUpdateManifest GitHubRelease(string version)
            {
                string url = OfficialUrl(version);
                return new AppUpdateManifest(version, url, new string('a', 64), null, url, "GITHUB-ASSET-SHA256");
            }
            string Serialize(GithubReleaseCache cache) =>
                JsonSerializer.Serialize(cache, OptimizerJsonContext.Default.GithubReleaseCache);

            File.WriteAllText(GithubReleaseCachePath,
                Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, GitHubRelease("99.0.0"))));
            AppUpdateCheck? newer = TryGithubReleaseCheckFromCache();
            if (newer == null || !newer.Available || newer.Manifest?.Version != "99.0.0")
                throw new InvalidOperationException("Newer cached GitHub release was not offered.");

            File.WriteAllText(GithubReleaseCachePath,
                Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, GitHubRelease(CurrentVersion))));
            AppUpdateCheck? same = TryGithubReleaseCheckFromCache();
            if (same == null || same.Available)
                throw new InvalidOperationException("Installed version was offered as an update.");

            string foreign = "https://example.com/" + GithubInstallerName;
            AppUpdateManifest[] tampered =
            {
                GitHubRelease("99.0.1") with { Sha256 = "not-a-digest" },
                new("99.0.2", foreign, new string('a', 64), null, foreign, "GITHUB-ASSET-SHA256"),
                GitHubRelease("99.0.3") with { Signature = null },
                GitHubRelease("99.0.4") with { SignatureAlgorithm = "RSA-PSS-SHA256" },
            };
            foreach (AppUpdateManifest manifest in tampered)
            {
                File.WriteAllText(GithubReleaseCachePath,
                    Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, manifest)));
                if (TryGithubReleaseCheckFromCache() != null)
                    throw new InvalidOperationException(
                        "Tampered GitHub release cache was accepted: " + manifest.Version);
            }

            File.WriteAllText(GithubReleaseCachePath, Serialize(new GithubReleaseCache(
                DateTimeOffset.UtcNow - GithubReleaseCacheMaxAge - TimeSpan.FromDays(2), GitHubRelease("99.0.5"))));
            if (TryGithubReleaseCheckFromCache() != null)
                throw new InvalidOperationException("Expired GitHub release cache was accepted.");

            return "UPDATE_GITHUB_CACHE_SMOKE_OK newer=1 current=1 rejected=5 network=0";
        }
        finally
        {
            try
            {
                if (previous == null) { if (File.Exists(GithubReleaseCachePath)) File.Delete(GithubReleaseCachePath); }
                else File.WriteAllText(GithubReleaseCachePath, previous);
            }
            catch { }
        }
    }

    private static void PruneDownloads(string? preservePath = null)
    {
        try
        {
            if (!Directory.Exists(UpdatesRoot)) return;
            DateTime stalePartCutoff = DateTime.UtcNow - TimeSpan.FromDays(1);
            foreach (string part in Directory.EnumerateFiles(UpdatesRoot, "*.part"))
            {
                try
                {
                    var info = new FileInfo(part);
                    if (info.LastWriteTimeUtc < stalePartCutoff) info.Delete();
                }
                catch { }
            }

            DateTime installerCutoff = DateTime.UtcNow - TimeSpan.FromDays(14);
            var installers = Directory.EnumerateFiles(UpdatesRoot, "*.exe")
                .Select(path => new FileInfo(path))
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .ToArray();

            for (int i = 0; i < installers.Length; i++)
            {
                string full = installers[i].FullName;
                if (!string.IsNullOrWhiteSpace(preservePath) &&
                    string.Equals(full, preservePath, StringComparison.OrdinalIgnoreCase))
                    continue;

                bool overCount = i >= 2;
                bool expired = installers[i].LastWriteTimeUtc < installerCutoff;
                if (!overCount && !expired) continue;
                try { installers[i].Delete(); } catch { }
            }
        }
        catch (Exception ex) { LogService.Error("update", "Update cache cleanup failed", ex); }
    }

    internal static void RunRetentionSmoke()
    {
        LogService.Info("update", RunDownloadPathSafetySmoke());
        LogService.Info("update", RunGithubReleaseCacheSmoke());
        Directory.CreateDirectory(UpdatesRoot);
        string id = Guid.NewGuid().ToString("N");
        string oldExe = Path.Combine(UpdatesRoot, $"smoke-old-{id}.exe");
        string oldPart = Path.Combine(UpdatesRoot, $"smoke-old-{id}.part");
        string keepExe = Path.Combine(UpdatesRoot, $"smoke-keep-{id}.exe");
        try
        {
            File.WriteAllText(oldExe, "old");
            File.WriteAllText(oldPart, "part");
            File.WriteAllText(keepExe, "keep");
            File.SetLastWriteTimeUtc(oldExe, DateTime.UtcNow - TimeSpan.FromDays(30));
            File.SetLastWriteTimeUtc(oldPart, DateTime.UtcNow - TimeSpan.FromDays(2));
            File.SetLastWriteTimeUtc(keepExe, DateTime.UtcNow);

            PruneDownloads(keepExe);

            if (File.Exists(oldExe)) throw new InvalidOperationException("Expired update installer was not pruned.");
            if (File.Exists(oldPart)) throw new InvalidOperationException("Expired partial update was not pruned.");
            if (!File.Exists(keepExe)) throw new InvalidOperationException("Preserved update installer was pruned.");
            Version? assemblyVersion = typeof(AppUpdateService).Assembly.GetName().Version;
            if (assemblyVersion == null || CurrentVersion != $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}")
                throw new InvalidOperationException("Runtime update version does not match assembly version.");
            // Public marketing version is deliberately two-part; full
            // assembly identity stays monotonic for updater/downgrade checks.
            if (RuntimeVersionInfo.PublicVersion(typeof(AppUpdateService).Assembly) !=
                    $"{assemblyVersion.Major}.{assemblyVersion.Minor}" ||
                RuntimeVersionInfo.PublicVersion(CurrentVersion) !=
                    $"{assemblyVersion.Major}.{assemblyVersion.Minor}" ||
                RuntimeVersionInfo.PublicVersion("16.114.263") != "16.114" ||
                !IsNewerVersion("16.115.0", "16.114.262"))
                throw new InvalidOperationException("Public/internal version separation regression.");
            if (!IsNewerVersion("16.100.0", "15.4.1493") ||
                !IsNewerVersion("16.100.1", "16.100.0") ||
                IsNewerVersion("16.100.0", "16.100.0") ||
                IsNewerVersion("15.4.1493", "16.100.0") ||
                IsNewerVersion("invalid", "16.100.0"))
                throw new InvalidOperationException("Update version ordering regression.");

            LogService.Info("update", $"UPDATE_RETENTION_SMOKE_OK version={CurrentVersion}");
        }
        finally
        {
            try { if (File.Exists(oldExe)) File.Delete(oldExe); } catch { }
            try { if (File.Exists(oldPart)) File.Delete(oldPart); } catch { }
            try { if (File.Exists(keepExe)) File.Delete(keepExe); } catch { }
        }
    }

    private static async Task<(Stream Stream, long? Total)> OpenDownloadStreamAsync(string url, CancellationToken token)
    {
        if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            string path = new Uri(url).LocalPath;
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return (file, file.Length);
        }

        HttpResponseMessage response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        return (new ResponseOwnedStream(await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false), response), total);
    }

    private sealed class ResponseOwnedStream(Stream inner, HttpResponseMessage owner) : Stream
    {
        private int _disposed;
        public override bool CanRead => inner.CanRead; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => inner.Length; public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush(); public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => inner.ReadAsync(buffer, token);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                inner.Dispose();
                owner.Dispose();
            }
            base.Dispose(disposing);
        }
        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                await inner.DisposeAsync().ConfigureAwait(false);
                owner.Dispose();
            }
            await base.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }

    public static Process LaunchInstallerForUpdate(
        string path, string? expectedSha256 = null, bool silent = false, int updateSourcePid = 0)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Update installer nebyl nalezen.", path);
        string fullPath = Path.GetFullPath(path);
        string trustedRoot = Path.GetFullPath(UpdatesRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(trustedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Update installer není v důvěryhodné složce aktualizací.");
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            using var stream = File.OpenRead(fullPath);
            string actual = Convert.ToHexString(SHA256.HashData(stream));
            if (!actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    "SHA-256 staženého installeru se před spuštěním změnil; aktualizace byla zablokována.");
        }
        // Instalátor z tohoto PID odvozuje, které proces má před úklidem nechat
        // doběhnout. Popup pouštěný na pozadí čeká na instalátor, takže vlastní
        // identita by zaručeně znamenala zbytečných 2,5 s a následné zabití.
        int sourcePid = updateSourcePid > 0 ? updateSourcePid : Environment.ProcessId;
        string arguments = silent
            ? "--silent-install --update-from " + sourcePid
            : "--update-from " + sourcePid;
        var info = new ProcessStartInfo(fullPath, arguments)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory
        };
        var started = Process.Start(info);
        if (started == null)
            throw new InvalidOperationException("Update installer se nepodařilo spustit.");
        return started;
    }

    public static bool IsSuccessfulInstallerExitCode(int code) => code == 0 || code == 1641 || code == 3010;
}
