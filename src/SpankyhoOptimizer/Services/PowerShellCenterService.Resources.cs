using System.Text.RegularExpressions;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    public static async Task<string> EnsurePSResourceGetAsync(CancellationToken token = default)
    {
        string? readyVersion = await Task.Run(
            () => TryGetReadyPSResourceGetVersionAsync(token), token).ConfigureAwait(false);
        if (readyVersion is not null)
        {
            InvalidateStatusCache();
            return "PSResourceGet " + readyVersion;
        }

        string? installedVersion = await TryGetInstalledPSResourceGetVersionInProcessAsync(token).ConfigureAwait(false);
        if (installedVersion is not null)
        {
            InvalidateStatusCache();
            return installedVersion;
        }

        const string script = """
$ErrorActionPreference='Stop'
if(Get-Command Install-PSResource -ErrorAction SilentlyContinue){
  $m=Get-Module -ListAvailable Microsoft.PowerShell.PSResourceGet | Sort-Object Version -Descending | Select-Object -First 1
  if($m -and $m.Version){
    "PSResourceGet $($m.Version)"
    exit 0
  }
}
if(-not (Get-Command Install-Module -ErrorAction SilentlyContinue)){ throw 'PowerShellGet/Install-Module není dostupný.' }
Install-Module Microsoft.PowerShell.PSResourceGet -Scope CurrentUser -Force -AllowClobber -Repository PSGallery
Import-Module Microsoft.PowerShell.PSResourceGet -Force
$m=Get-Module Microsoft.PowerShell.PSResourceGet
if(-not $m -or -not $m.Version){ throw 'PSResourceGet nehlásil verzi po instalaci.' }
"PSResourceGet $($m.Version)"
""";
        string result = await RunPwshTextGuardedAsync(script, TimeSpan.FromMinutes(5), token).ConfigureAwait(false);
        return result;
    }

    // A pwsh mutation may finish before a later read-back line throws or the
    // token cancels; the caches must not keep serving pre-mutation state.
    private static async Task<string> RunPwshTextGuardedAsync(string script, TimeSpan timeout, CancellationToken token)
    {
        try
        {
            return await RunPwshTextAsync(script, timeout, token).ConfigureAwait(false);
        }
        finally
        {
            InvalidateStatusCache();
        }
    }

    private static async Task<string?> TryGetInstalledPSResourceGetVersionInProcessAsync(CancellationToken token)
    {
        const string script = """
$ErrorActionPreference='Stop'
if(Get-Command Install-PSResource -ErrorAction SilentlyContinue){
  $m=Get-Module -ListAvailable Microsoft.PowerShell.PSResourceGet | Sort-Object Version -Descending | Select-Object -First 1
  if($m -and $m.Version){
    "PSResourceGet $($m.Version)"
  } else {
    'SPANKY_PSRESOURCE_MISSING'
  }
} else {
  'SPANKY_PSRESOURCE_MISSING'
}
""";
        string? text = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromSeconds(20), "Kontrola PSResourceGet překročila časový limit.", token).ConfigureAwait(false);
        if (text is null || string.Equals(text.Trim(), "SPANKY_PSRESOURCE_MISSING", StringComparison.Ordinal))
            return null;
        return text;
    }

    private static async Task<string?> TryGetReadyPSResourceGetVersionAsync(CancellationToken token)
    {
        const string moduleName = "Microsoft.PowerShell.PSResourceGet";
        string[]? paths = GetPowerShell7ModulePaths();
        if (paths is null || paths.Length == 0) return null;
        string[]? versions = await TryReadModuleVersionsAsync([moduleName], paths, token).ConfigureAwait(false);
        if (versions is null || versions[0] == "Missing" ||
            !Version.TryParse(versions[0], out Version? expectedVersion)) return null;

        try
        {
            foreach (string root in paths)
            {
                token.ThrowIfCancellationRequested();
                string moduleDirectory = Path.Combine(root, moduleName);
                if (!Directory.Exists(moduleDirectory)) continue;
                foreach (string child in Directory.EnumerateDirectories(moduleDirectory))
                {
                    token.ThrowIfCancellationRequested();
                    string manifest = Path.Combine(child, moduleName + ".psd1");
                    if (!Version.TryParse(Path.GetFileName(child), out Version? directoryVersion) ||
                        directoryVersion != expectedVersion || !File.Exists(manifest)) continue;
                    return await ModuleManifestExportsCommandAsync(manifest, "Install-PSResource", token)
                        .ConfigureAwait(false) ? expectedVersion.ToString() : null;
                }

                string unversioned = Path.Combine(moduleDirectory, moduleName + ".psd1");
                if (!File.Exists(unversioned) ||
                    !Version.TryParse(ReadDeclaredModuleVersion(unversioned), out Version? declaredVersion) ||
                    declaredVersion != expectedVersion) continue;
                return await ModuleManifestExportsCommandAsync(unversioned, "Install-PSResource", token)
                    .ConfigureAwait(false) ? expectedVersion.ToString() : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    private static async Task<bool> ModuleManifestExportsCommandAsync(
        string manifestPath, string commandName, CancellationToken token)
    {
        string data = await File.ReadAllTextAsync(manifestPath, token).ConfigureAwait(false);
        data = SingleQuotedHereStringRegex().Replace(data, string.Empty);
        data = DoubleQuotedHereStringRegex().Replace(data, string.Empty);
        string previous;
        do
        {
            previous = data;
            data = BlockCommentRegex().Replace(data, string.Empty);
        } while (!string.Equals(data, previous, StringComparison.Ordinal));

        if (data.Contains("<#", StringComparison.Ordinal) ||
            data.Contains("@'", StringComparison.Ordinal) ||
            data.Contains("@\"", StringComparison.Ordinal))
            return false;

        var exports = ModuleExportsFieldRegex().Matches(data);
        foreach (Match export in exports)
        {
            string value = export.Groups["value"].Value;
            if (Regex.IsMatch(value,
                    @"(?i)(?:^|[\s,(])['""]" + Regex.Escape(commandName) +
                    @"['""](?:$|[\s,)])", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500)) ||
                WildcardExportRegex().IsMatch(value))
                return true;
        }
        return false;
    }


}
