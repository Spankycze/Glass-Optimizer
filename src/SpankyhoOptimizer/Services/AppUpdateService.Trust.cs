using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    private const string UpdatePublicKey = "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAvOufTXMQhxrnoft4U+ocIhAx6QtKmSTr/+Gt16PTN3u+ErKqBu3zbrPfczix3eofG4rya1NkajeNHN95AuNhihUZ9Ei1eLn3wRQL7ys8iY5GcvUmp5R8GFF2Q779ZnE+X6nZZq+UTv+EHLL8l7zEZz+xNCO51VH3ks7XZJIo3gu+HAtjzWhXKb5zcRk+WgYcfR5y/Amo+xC4ZG1+PExZDdOWqZUxoi3soAo5yro8cMOfdSgoLkeHOhidC512HG1pMhmxi3Yyre0cgO6LjyLTq2wbD+Zx/b+ZEVQnlwPuRIL24VMW/Z+/zcltQGv1t/ltFV8Aze6jEMaranlMZ5RTmO7FAa+MBCiYY5hmZzFWaAOrxWkRxCmnFxjm/xBbhYl7f2MPtiiQmS351I2VZea/wimM0LVcgQucc1E3SDwOvoeTy9zLNaW0WQN149FLiBCGLand1BN/KJXwcqKIB+DNE15R+dVq60Gdjt8j0LGWxEMCqZV4XtFsqkE6l5aASiIRAgMBAAE=";

    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Sha256HexRegex();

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
}
