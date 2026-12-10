using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiWorkloadForecastService
{

    public void PersistPhase()
    {
        try
        {
            if (_native is not null)
            {
                if (RustNativeCore.TryReadAiWorkloadForecastState(
                        _native, out double[] active, out double[] game, out int[] count))
                {
                    _active = active;
                    _game = game;
                    _count = count;
                }
                else
                {
                    // A failed export says only that this handle cannot give
                    // its accumulator back right now. The managed mirror still
                    // holds the model that was loaded and last synced, so drop
                    // the handle and keep those values dirty instead of
                    // writing zeroes over weeks of learned quiet hours.
                    _native.Dispose();
                    _native = null;
                    _statistics = null;
                    return;
                }
            }
            AtomicFileService.WriteAllBytesAtomic(_path,
                JsonSerializer.SerializeToUtf8Bytes(new State(_active, _game, _count)));
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Info("ai-system", "Workload forecast save failed: " + ex.Message);
        }
    }
}
