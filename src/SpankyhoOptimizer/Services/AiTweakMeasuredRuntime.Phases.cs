using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    public void QueueTickPhase(AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, CancellationToken token)
    {
        lock (_queueGate)
        {
            if (_path == DefaultPath)
            {
                if (_productionRegistryAutomationRetired)
                    return;
                if (_worker != null && !_worker.IsCompleted)
                    return;

                _workerCancellation?.Dispose();
                _workerCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                _workerCancellation.CancelAfter(TimeSpan.FromSeconds(30));
                var retirementToken = _workerCancellation.Token;
                _worker = Task.Run(async () =>
                {
                    try
                    {
                        await RestoreAllAsync(retirementToken).ConfigureAwait(false);
                        _productionRegistryAutomationRetired = true;
                        _lastAction = "Production registry-tweak AI retired; protected sections stay manual";
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        _lastError = ex.GetBaseException().Message;
                        LogService.Error("ai-performance", "Registry-tweak retirement failed", ex);
                    }
                }, CancellationToken.None);
                return;
            }

            if (_worker != null && !_worker.IsCompleted)
            {
                if (!config.Enabled || !config.TweaksEnabled || gameActive || load > 35 ||
                    !AiSharedDecisionContextService.AllowsMutation())
                    _workerCancellation?.Cancel();
                return;
            }
            if (!AiSharedDecisionContextService.AllowsMutation()) return;
            long queueStamp = Stopwatch.GetTimestamp();
            if (!AiTweakMonotonicTimingPolicy.MayQueue(
                    _lastQueuedStamp, queueStamp, Stopwatch.Frequency)) return;
            _lastQueuedStamp = queueStamp;
            _workerCancellation?.Dispose();
            _workerCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            _workerCancellation.CancelAfter(TimeSpan.FromSeconds(25));
            var ct = _workerCancellation.Token;
            _worker = Task.Run(async () =>
            {
                try { await TickAsync(config, realIdle, load, gameActive, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _lastError = ex.GetBaseException().Message; LogService.Error("ai-performance", "System performance worker failed", ex); }
            }, CancellationToken.None);
        }
    }
}

