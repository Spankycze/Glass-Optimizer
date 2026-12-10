using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ZoicwareToolsService
{

    internal static async Task<string> PrepareHardenedRuntimeScriptAsyncPhase(string sourceScript, CancellationToken token, string runtime)
    {
        try
        {
            if (IsFreshHardenedRuntime(sourceScript, runtime)) return runtime;

            string text = await File.ReadAllTextAsync(sourceScript, token).ConfigureAwait(false);
            int first = text.IndexOf(TrustedInstallerWaitNeedle, StringComparison.Ordinal);
            int second = first < 0 ? -1 : text.IndexOf(TrustedInstallerWaitNeedle, first + TrustedInstallerWaitNeedle.Length, StringComparison.Ordinal);
            string hardened;
            if (first >= 0 && second < 0)
            {
                string replacement = $"$__spankyWait=0;while(-not $R.WaitForExit({TrustedInstallerHeartbeatMs})){{$__spankyWait+={TrustedInstallerHeartbeatMs};Write-Output ('[Spanky] TrustedInstaller child still running... '+[int]($__spankyWait/1000)+'s');if($__spankyWait-ge {TrustedInstallerChildTimeoutMs}){{try{{$R.Kill()}}catch{{}};throw 'Spankyho Optimizer: TrustedInstaller child timeout after {TrustedInstallerChildTimeoutMs / 1000}s'}}}}";
                hardened = text[..first] + replacement + text[(first + TrustedInstallerWaitNeedle.Length)..];
            }
            else if (first < 0 && HasNativeTrustedInstallerLifecycle(text))
            {
                hardened = text + Environment.NewLine + TrustedInstallerNativeGuardMarker + Environment.NewLine;
            }
            else
            {
                throw new InvalidDataException("RemoveWindowsAI TrustedInstaller guard neodpovídá podporovanému upstream tvaru.");
            }

            string temp = runtime + ".new";
            // PowerShellRunner executes this file with Windows PowerShell 5.1,
            // which decodes a byte-order-mark-less script in the ANSI codepage.
            // ReadAllText already normalised the upstream text (it detects the
            // upstream BOM itself), so the copy we publish must carry the mark
            // or every non-ASCII character in it - the upstream copyright
            // symbol, option names, messages - arrives mangled at run time.
            await File.WriteAllTextAsync(temp, hardened, PowerShellScriptEncoding, token).ConfigureAwait(false);
            File.Move(temp, runtime, true);
            File.SetLastWriteTimeUtc(runtime, File.GetLastWriteTimeUtc(sourceScript));
            LogService.Info("ai", $"AI_RUNTIME_HARDENED timeoutSec={TrustedInstallerChildTimeoutMs / 1000} sourceBytes={text.Length} runtimeBytes={hardened.Length}");
            return runtime;
        }
        finally { AiRuntimeGate.Release(); }
    }
}
