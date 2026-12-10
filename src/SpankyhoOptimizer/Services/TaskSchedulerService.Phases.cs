using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed partial class TaskSchedulerService
{

    public async Task<string[]> SetEnabledBatchAsyncPhase(CancellationToken token, (string Path, bool Enabled)[] approved, bool dispatched, string[] result)
    {
        try
        {
            dispatched = true;
            if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
            {
                var payload = new TaskStateBatchRequest(approved.Select(x => new TaskStateChangeRequest(x.Path, x.Enabled)).ToArray());
                result = await WorkerClientService.RunAsync<string[]>(
                    "task-set-batch",
                    WorkerPayloads.Encode(payload),
                    TimeSpan.FromMinutes(2),
                    token).ConfigureAwait(false);
            }
            else
            {
                result = await Task.Run(() => TaskSchedulerComService.SetEnabledBatch(approved, token), CancellationToken.None)
                    .WaitAsync(token).ConfigureAwait(false);
            }
            if (result.Length == 0)
            {
                var paths = approved.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var states = await Task.Run(() => TaskSchedulerComService.GetRuntimeStates(paths, token), CancellationToken.None)
                    .WaitAsync(token).ConfigureAwait(false);
                var verifyErrors = approved
                    .Where(x => !states.TryGetValue(x.Path, out var state) || state.Enabled != x.Enabled)
                    .Select(x => $"{x.Path}: read-back nepotvrdil stav {x.Enabled}.")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (verifyErrors.Length == 0)
                {
                    UpdateCachedStates(approved);
                }
                else
                {
                    InvalidateCache();
                    result = verifyErrors;
                }
            }
            else
            {
                InvalidateCache();
            }
            LogService.Info("tasks", $"Task batch changed and read-back checked: requested={approved.Length} errors={result.Length}");
            return result;
        }
        catch
        {
            // Same rule as the single change: a dispatched batch may be partially
            // applied before the worker call or the read-back throws or is
            // canceled, and both caches must stop serving the old states.
            if (dispatched) InvalidateCache();
            throw;
        }
    }
}
