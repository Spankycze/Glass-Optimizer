using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private static async Task<PowerShellCenterStatus> LoadStatusFreshAsyncPhase(CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        // Native module discovery performs synchronous directory enumeration and
        // manifest reads before its first await. Never run that cold I/O on the UI thread.
        var native = await Task.Run(() => TryGetNativeStatusAsync(token), token).ConfigureAwait(false);
        if (native != null)
        {
            Interlocked.Increment(ref _statusNativeLoads);
            LogService.Info("performance", "POWERSHELL_CENTER_STATUS source=native pwshStarts=0 ms=" + elapsed.ElapsedMilliseconds);
            return native;
        }
        const string script = """
$ErrorActionPreference='SilentlyContinue'
function Ver([string]$Name) {
  $m = Get-Module -ListAvailable -Name $Name | Sort-Object Version -Descending | Select-Object -First 1
  if($m){ return $m.Version.ToString() }
  return ''
}
$omp=''
$c=Get-Command oh-my-posh -ErrorAction SilentlyContinue
if($c){
  try { $omp = (& $c.Source version 2>$null | Select-Object -First 1).ToString().Trim() } catch {}
}
@(
  $PSVersionTable.PSVersion.ToString(),
  (Ver 'PSReadLine'),
  (Ver 'Microsoft.PowerShell.PSResourceGet'),
  (Ver 'PSScriptAnalyzer'),
  (Ver 'Microsoft.WinGet.Client'),
  (Ver 'Terminal-Icons'),
  $omp
) -join '|'
""";
        string? text = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromSeconds(20), "Stav PowerShell Centeru překročil časový limit.", token).ConfigureAwait(false);
        if (text is null)
        {
            Interlocked.Increment(ref _statusProcessLoads);
            // Starting pwsh can do synchronous process/discovery work before the async
            // pipeline yields. Keep that cold path away from the UI thread.
            text = await Task.Run(
                () => RunPwshTextAsync(script, TimeSpan.FromSeconds(20), token),
                token).ConfigureAwait(false);
            LogService.Info("performance", "POWERSHELL_CENTER_STATUS source=pwsh pwshStarts=1 ms=" + elapsed.ElapsedMilliseconds);
        }
        else
        {
            Interlocked.Increment(ref _statusInProcessLoads);
            LogService.Info("performance", "POWERSHELL_CENTER_STATUS source=inprocess pwshStarts=0 ms=" + elapsed.ElapsedMilliseconds);
        }
        string[] p = text.Split('|');
        string At(int i) => i < p.Length && !string.IsNullOrWhiteSpace(p[i]) ? p[i].Trim() : "Missing";
        return new PowerShellCenterStatus(At(0), At(1), At(2), At(3), At(4), At(5), At(6));
    }
}

