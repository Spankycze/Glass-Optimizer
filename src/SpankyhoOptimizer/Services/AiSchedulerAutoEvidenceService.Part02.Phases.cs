using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class AiSchedulerAutoEvidenceService
{

    internal static void QueueIfDuePhase(int generation, long now)
    {
        try
        {
            _ = Task.Run(() =>
            {
                Evidence result = default;
                try
                {
                    if (IsFreshQueuedProbe(now, Stopwatch.GetTimestamp(),
                            Stopwatch.Frequency) && IsCurrentAdmission(generation))
                        result = Probe(() => IsCurrentAdmission(generation));
                }
                catch (Exception)
                {
                    // Unsupported API or transient failure is optional.
                    // Do not add per-tick production diagnostic overhead.
                }
                finally
                {
                    lock (EvidenceLock)
                    {
                        if (_admissionOpen && generation == _admissionGeneration)
                        {
                            if (HasCompleteNativeEvidence(result))
                            {
                                _last = result;
                                _consecutiveIncompleteProbes = 0;
                            }
                            else
                            {
                                // Never keep an old severe-jitter veto after a
                                // more recent probe could not substantiate it.
                                _last = default;
                                _consecutiveIncompleteProbes = Math.Min(
                                    MaximumQuickRetries + 1,
                                    _consecutiveIncompleteProbes + 1);
                            }
                        }
                    }
                    Volatile.Write(ref _running, 0);
                }
            });
        }
        catch (Exception)
        {
            Volatile.Write(ref _running, 0);
        }
    }
}
