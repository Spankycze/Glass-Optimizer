using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task SetServiceDisabledAsyncPhase(string service, bool disabled, CancellationToken ct)
    {
        try
        {
            await ExecuteServiceStartMutationAsync(
                disabled, service,
                token =>
                {
                    token.ThrowIfCancellationRequested();
                    return Task.FromResult(ServiceSafetyService.ReadStartType(service));
                },
                (observed, token) =>
                    CaptureOrReadServiceOriginalAsync(service, observed, token),
                token => LoadServiceOriginalAsync(service, token),
                (desired, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!NativeCore.ChangeServiceStartType(service, (uint)desired, out int error))
                        throw new IOException(
                            "SCM odmítl změnu Start služby " + service + ", error=" + error);
                    ServiceCatalogService.InvalidateCache();
                    return Task.CompletedTask;
                },
                token =>
                {
                    token.ThrowIfCancellationRequested();
                    if (!ServiceSafetyService.CanDisable(service))
                        throw new InvalidOperationException(
                            ServiceSafetyService.ExplainBlock(service));
                    return Task.CompletedTask;
                }, ct).ConfigureAwait(false);
        }
        finally
        {
            ServiceStartTransactionGate.Release();
        }
    }
}
