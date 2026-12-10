using System.Text.RegularExpressions;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{
    public static async Task<string> InstallResourceAsync(string name, CancellationToken token = default)
    {
        string safe;
        bool isWinGetClient;
        if (RustNativeCore.TrySanitizePowerShellModuleName(name, out string nativeSafe, out bool nativeWinGet))
        {
            safe = nativeSafe;
            isWinGetClient = nativeWinGet;
        }
        else
        {
            safe = (name ?? string.Empty).Replace("'", "''").Trim();
            isWinGetClient = string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase);
        }
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        }
        finally
        {
            // Install-PSResource may have completed before a later read-back
            // line throws or the token cancels; stale version caches must not
            // survive a mutation that already happened.
            if (isWinGetClient)
                InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

    public static async Task<string> UpdateResourceAsync(string name, CancellationToken token = default)
    {
        string safe;
        bool isWinGetClient;
        if (RustNativeCore.TrySanitizePowerShellModuleName(name, out string nativeSafe, out bool nativeWinGet))
        {
            safe = nativeSafe;
            isWinGetClient = nativeWinGet;
        }
        else
        {
            safe = (name ?? string.Empty).Replace("'", "''").Trim();
            isWinGetClient = string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase);
        }
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "$installed=$null\n" +
            "try { $installed=Get-InstalledPSResource -Name '" + safe + "' -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}\n" +
            "if($installed){\n" +
            "  Update-PSResource -Name '" + safe + "' -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet\n" +
            "} else {\n" +
            "  Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "}\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci/aktualizaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        }
        finally
        {
            if (isWinGetClient)
                InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

    public static async Task<string> UpdateManagedResourcesAsync(CancellationToken token = default)
    {
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        const string script = """
$ErrorActionPreference='Stop'
Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop
$names=@('PSReadLine','PSScriptAnalyzer','Terminal-Icons','Microsoft.WinGet.Client','PSFzf','posh-git')
$out=@()
$errors=@()
foreach($name in $names){
  $m=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
  if(-not $m){ continue }
  try {
    $installed=$null
    try { $installed=Get-InstalledPSResource -Name $name -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}
    if($installed){
      Update-PSResource -Name $name -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet
    } else {
      Install-PSResource -Name $name -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet
    }
    $n=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
    $out += "$name $($n.Version)"
  } catch {
    $errors += "$name ERROR: $($_.Exception.Message)"
  }
}
if($errors.Count){ throw ('Managed resource update failed: ' + ($errors -join '; ')) }
$out -join [Environment]::NewLine
""";
        string result;
        try
        {
            result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(12), token).ConfigureAwait(false);
        }
        finally
        {
            // The batch script keeps going after a per-module failure and
            // throws only at the end, yet earlier modules were already
            // updated on disk; cancel mid-run has the same effect.
            InvalidateWinGetClientAvailabilityCache();
            InvalidateStatusCache();
        }
        return result;
    }

    public static async Task<string> EnsurePSReadLineAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSReadLine", token).ConfigureAwait(false);

    public static async Task<string> EnsureWinGetClientAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("Microsoft.WinGet.Client", token).ConfigureAwait(false);

    public static async Task<string> EnsurePSScriptAnalyzerAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSScriptAnalyzer", token).ConfigureAwait(false);

    public static async Task<string> EnsureTerminalIconsAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("Terminal-Icons", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module Terminal-Icons -ErrorAction SilentlyContinue"), "Terminal-Icons");
        return result;
    }

    public static async Task<string> EnsurePSFzfAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("PSFzf", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module PSFzf -ErrorAction SilentlyContinue"), "PSFzf");
        return result;
    }

    public static async Task<string> EnsurePoshGitAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("posh-git", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module posh-git -ErrorAction SilentlyContinue"), "posh-git");
        return result;
    }

    private static async Task<string> InstallOrUpdateResourceAsync(string name, CancellationToken token)
    {
        var modules = await GetManagedModulesAsync(token).ConfigureAwait(false);
        bool installed = modules.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.Installed);
        return installed
            ? await UpdateResourceAsync(name, token).ConfigureAwait(false)
            : await InstallResourceAsync(name, token).ConfigureAwait(false);
    }

    public static async Task<string> EnsureOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "install --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        bool isOk = RustNativeCore.TryClassifyWinGetExit(result.Success, result.ExitCode, isInstall: true, out bool nativeOk)
            ? nativeOk
            : result.Success || result.ExitCode == unchecked((int)0x8A15002B);
        if (!isOk)
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh připraven." : result.StdOut.Trim();
    }

    public static async Task<string> UpdateOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "upgrade --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        bool isOk = RustNativeCore.TryClassifyWinGetExit(result.Success, result.ExitCode, isInstall: false, out bool nativeOk)
            ? nativeOk
            : result.Success;
        if (!isOk)
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh aktualizován." : result.StdOut.Trim();
    }
}
