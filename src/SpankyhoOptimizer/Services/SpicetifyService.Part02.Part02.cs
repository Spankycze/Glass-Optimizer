using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SpicetifyService
{
    public static async Task<ProcessResult> InstallMarketplaceAsync(CancellationToken token)
    {
        string exe = ResolveExecutable();
        if (!File.Exists(exe)) return new ProcessResult(2, string.Empty, "Spicetify není nainstalované.");
        // Fetch with .NET over HTTPS, pin the exact upstream commit and stage
        // a bounded script locally. Never Invoke-Expression a moving URL.
        string stage = Path.Combine(Path.GetTempPath(), "SpankyMarketplace-" + Guid.NewGuid().ToString("N"));
        ProcessResult install;
        try
        {
            var (commit, bytes) = await DownloadPinnedMarketplaceInstallerAsync(token).ConfigureAwait(false);
            Directory.CreateDirectory(stage);
            string source = Path.Combine(stage, "marketplace-install.ps1");
            string wrapper = Path.Combine(stage, "invoke-marketplace.ps1");
            await File.WriteAllBytesAsync(source, bytes, token).ConfigureAwait(false);
            string dir = Path.GetDirectoryName(exe) ?? string.Empty;
            string entry = RustNativeCore.TrySpicetifyBuildMarketplaceWrapper(dir, source, out string nativeEntry)
                ? nativeEntry
                : "$ErrorActionPreference='Stop'; $env:Path='" + EscapePs(dir) +
                  ";'+$env:Path; & '" + EscapePs(source) + "'";
            await File.WriteAllTextAsync(wrapper, entry, new UTF8Encoding(true), token).ConfigureAwait(false);
            LogService.Info("spicetify", "MARKETPLACE_EXEC_PINNED commit=" + commit[..12]);
            install = await UnelevatedProcessRunner.RunAsync(
                "powershell.exe", "-NoLogo -NoProfile -ExecutionPolicy Bypass -File \"" + wrapper + "\"",
                TimeSpan.FromMinutes(4), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return new ProcessResult(1, string.Empty, ex.Message); }
        finally
        {
            // A canceled or nonzero-exit installer run may still have written
            // the marketplace before dying; drop the status cache unconditionally
            // so the next read reflects what the process actually left behind.
            InvalidateStatusCache();
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
            catch (Exception ex) { LogService.Info("spicetify", "Marketplace staging cleanup: " + ex.Message); }
        }
        if (!install.Success) return install;

        SpicetifyStatus afterInstall = await GetStatusAsync(token).ConfigureAwait(false);
        if (!afterInstall.MarketplaceInstalled)
        {
            string marketplaceRoot = Path.Combine(CustomAppsRoot, "marketplace");
            bool filesReady = Directory.Exists(marketplaceRoot) &&
                              File.Exists(Path.Combine(marketplaceRoot, "manifest.json")) &&
                              File.Exists(Path.Combine(marketplaceRoot, "index.js"));
            if (filesReady)
            {
                ProcessResult repair = await RunCliAsync("config custom_apps marketplace", token, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (repair.Success)
                {
                    if (afterInstall.SpotifyInstalled)
                    {
                        ProcessResult repairApply = await ApplyAsync(token).ConfigureAwait(false);
                        if (!repairApply.Success) return repairApply;
                    }
                    InvalidateStatusCache();
                    afterInstall = await GetStatusAsync(token).ConfigureAwait(false);
                    if (afterInstall.MarketplaceInstalled)
                        LogService.Info("spicetify", "MARKETPLACE_AUTO_REPAIR_OK custom_apps=marketplace");
                }
            }

            if (!afterInstall.MarketplaceInstalled)
            {
                string reason = MarketplaceReadbackReason(afterInstall.SpicetifyInstalled);
                return new ProcessResult(3, install.StdOut,
                    "Marketplace installer skončil bez ověřeného výsledku: " + reason +
                    (string.IsNullOrWhiteSpace(install.StdErr) ? string.Empty : Environment.NewLine + install.StdErr));
            }
        }

        if (afterInstall.SpotifyInstalled)
        {
            ProcessResult apply = await ApplyAsync(token).ConfigureAwait(false);
            if (!apply.Success)
            {
                string stdout = string.Join(Environment.NewLine,
                    new[] { install.StdOut, apply.StdOut }.Where(x => !string.IsNullOrWhiteSpace(x)));
                string stderr = "Marketplace je nakonfigurovaný, ale finální Spicetify apply selhalo." +
                    (string.IsNullOrWhiteSpace(apply.StdErr) ? string.Empty : Environment.NewLine + apply.StdErr);
                return new ProcessResult(apply.ExitCode, stdout, stderr);
            }
        }

        InvalidateStatusCache();
        SpicetifyStatus verified = await GetStatusAsync(token).ConfigureAwait(false);
        if (!verified.MarketplaceInstalled)
            return new ProcessResult(4, install.StdOut,
                "Marketplace read-back po apply selhal: " + MarketplaceReadbackReason(verified.SpicetifyInstalled));

        string outText = string.Join(Environment.NewLine, new[]
        {
            install.StdOut.Trim(),
            verified.SpotifyInstalled
                ? "Marketplace ověřen v configu a Spicetify apply dokončen."
                : "Marketplace ověřen v configu; Spotify není nainstalované, apply se přeskočilo."
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new ProcessResult(0, outText, install.StdErr);
    }

    public static async Task<ProcessResult> ApplyThemeAsync(string theme, string? scheme, CancellationToken token)
    {
        string args;
        if (!RustNativeCore.TrySpicetifyBuildThemeConfigArgs(theme, scheme, out args))
        {
            args = "config current_theme " + Quote(theme);
            if (!string.IsNullOrWhiteSpace(scheme)) args += " color_scheme " + Quote(scheme);
        }
        var config = await RunCliAsync(args, token, TimeSpan.FromSeconds(30));
        if (!config.Success) return config;
        return await ApplyAsync(token);
    }

    public static IReadOnlyList<string> GetColorSchemes(string theme)
    {
        string file = Path.Combine(ThemesRoot, theme, "color.ini");
        if (!File.Exists(file)) return Array.Empty<string>();
        try
        {
            byte[] rawBytes = File.ReadAllBytes(file);
            if (RustNativeCore.TrySpicetifyParseColorSchemes(rawBytes, out string[] nativeSchemes))
                return nativeSchemes;
            return File.ReadLines(file)
                .Select(x => x.Trim())
                .Where(x => x.Length > 2 && x[0] == '[' && x[^1] == ']')
                .Select(x => x[1..^1].Trim())
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch { return Array.Empty<string>(); }
    }

    public static void OpenConfigRoot() { Directory.CreateDirectory(ConfigRoot); ProcessRunner.Open(ConfigRoot); }
    public static void OpenThemesRoot() { Directory.CreateDirectory(ThemesRoot); ProcessRunner.Open(ThemesRoot); }
    public static void OpenExtensionsRoot() { Directory.CreateDirectory(ExtensionsRoot); ProcessRunner.Open(ExtensionsRoot); }
    public static void OpenCustomAppsRoot() { Directory.CreateDirectory(CustomAppsRoot); ProcessRunner.Open(CustomAppsRoot); }
    private static Task<ProcessResult> RunWingetAsync(string args, CancellationToken token)
    {
        _versionCache = null;
        _versionCacheAt = default;
        UserScopedCacheService.Remove("spicetify-version-v1");
        return UnelevatedProcessRunner.RunAsync("winget.exe", args, TimeSpan.FromMinutes(5), token);
    }

    private static Task<ProcessResult> RunCliAsync(string args, CancellationToken token, TimeSpan timeout)
    {
        string exe = ResolveExecutable();
        if (!File.Exists(exe)) return Task.FromResult(new ProcessResult(2, string.Empty, "Spicetify není nainstalované."));
        return UnelevatedProcessRunner.RunAsync(exe, args, timeout, token);
    }

    private static string ResolveExecutable()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] candidates =
        {
            Path.Combine(local, "spicetify", "spicetify.exe"),
            Path.Combine(local, "Microsoft", "WinGet", "Links", "spicetify.exe"),
            Path.Combine(local, "Microsoft", "WinGet", "Packages", "Spicetify.Spicetify_Microsoft.Winget.Source_8wekyb3d8bbwe", "spicetify.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", "spicetify.exe")
        };
        foreach (string candidate in candidates) if (File.Exists(candidate)) return candidate;
        try
        {
            string wingetPackages = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(wingetPackages))
            {
                string? wingetExe = Directory.EnumerateDirectories(wingetPackages, "Spicetify.Spicetify_*")
                    .Select(dir => Path.Combine(dir, "spicetify.exe"))
                    .FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(wingetExe)) return wingetExe;
            }
        }
        catch { }
        string? path = Environment.GetEnvironmentVariable("PATH");
        foreach (string part in (path ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { string candidate = Path.Combine(part.Trim(), "spicetify.exe"); if (File.Exists(candidate)) return candidate; } catch { }
        }
        return candidates[0];
    }

    private static bool DetectSpotify()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (File.Exists(Path.Combine(appData, "Spotify", "Spotify.exe"))) return true;
        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        try { return Directory.Exists(packages) && Directory.EnumerateDirectories(packages, "SpotifyAB.SpotifyMusic_*").Any(); }
        catch { return false; }
    }

    private static string[] ListDirectories(string path)
    {
        try { return Directory.Exists(path) ? Directory.EnumerateDirectories(path).Select(Path.GetFileName).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().OrderBy(x => x).ToArray() : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    private static string[] ListFiles(string path, string pattern)
    {
        try { return Directory.Exists(path) ? Directory.EnumerateFiles(path, pattern).Select(Path.GetFileName).Where(x => !string.IsNullOrWhiteSpace(x)).Cast<string>().OrderBy(x => x).ToArray() : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static string EscapePs(string value) => value.Replace("'", "''");
}
