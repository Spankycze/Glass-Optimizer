using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    private static async Task<bool> DeleteRegistryStartupItemAsyncPhase(StartupEntry item, CancellationToken token, int deleteKindCode)
    {
        if (deleteKindCode == RustNativeCore.StartupSourceKindRegistry)
        {
            if (!EvaluateAdmissibleRegistryStartupMove(item))
                throw new InvalidOperationException(
                    "Startup registry cesta, název, příkaz nebo registr view nejsou v povoleném rozsahu Run/RunOnce.");
            bool requiresElevation = EvaluateRequiresElevation(item, isDelete: true);
            if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator() && requiresElevation)
            {
                try
                {
                    await WorkerClientService.RunAsync<WorkerAck>(
                        "startup-delete",
                        WorkerPayloads.Encode(new StartupDeleteRequest(item)),
                        TimeSpan.FromSeconds(45),
                        token).ConfigureAwait(false);
                }
                finally { InvalidateCache(); }
                LogService.Info($"Startup registry item deleted via worker: {item.Name}");
                return true;
            }

            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    using var root = RegistryKey.OpenBaseKey(item.Hive, item.View);
                    string path = item.RunPath + (item.Enabled ? "" : DisabledSuffix);
                    using var key = root.OpenSubKey(path, writable: true)
                        ?? throw new InvalidOperationException("Položka po spuštění už neexistuje.");
                    object? value = key.GetValue(item.Name, null,
                        RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (value is null ||
                        !EvaluateMatchesExpectedRegistryCommand(value, item.Command) ||
                        !EvaluateMovableRegistryStartupValueKind(key.GetValueKind(item.Name)))
                        throw new InvalidOperationException(
                            "Startup příkaz se od inventáře změnil, smazání je zablokováno.");
                    token.ThrowIfCancellationRequested();
                    key.DeleteValue(item.Name, throwOnMissingValue: false);
                    if (key.GetValueNames().Any(x =>
                            string.Equals(x, item.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException(
                            "Read-back stále vidí startup hodnotu.");
                }, token).ConfigureAwait(false);
            }
            finally
            {
                // DeleteValue may have landed before an unexpected read-back
                // or registry failure throws; the toggle path already drops the
                // inventory in a finally, keep deletion symmetric.
                InvalidateCache();
            }
            LogService.Info($"Startup registry item deleted and verified: {item.Name}");
            return true;
        }
        return false;
    }
}
