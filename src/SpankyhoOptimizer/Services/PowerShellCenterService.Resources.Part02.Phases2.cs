using System.Text.RegularExpressions;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    public static async Task<string> InstallResourceAsyncPhase(CancellationToken token, string safe, bool isWinGetClient)
    {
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
}
