using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void QueuePowerRecommendedBatchPhase(CancellationToken token, int generation)
    {
        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "power" ||
                _powerRecommendedHost == null ||
                _powerRecommendedSettings == null ||
                _powerRecommendedQueuedGeneration != generation)
            {
                // Do not clear the pending state of a newer visit.
                if (_powerRecommendedQueuedGeneration == generation)
                    _powerRecommendedQueued = false;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            int start = _powerRecommendedRendered;
            // Cards take ~1–3 ms per three on the measured warm path.
            // Four per turn reduce dispatcher/layout churn without creating
            // all twelve controls during the first navigation frame.
            int end = Math.Min(start + 4, _powerRecommendedSettings.Length);
            for (int i = start; i < end; i++)
            {
                var card = PowerSettingCard(_powerRecommendedSettings[i]);
                card.HorizontalAlignment = HorizontalAlignment.Stretch;
                _powerRecommendedHost.Children.Add(card);
            }
            _powerRecommendedRendered = end;

            if (end < _powerRecommendedSettings.Length)
                QueuePowerRecommendedBatch(token, generation);
            else
                _powerRecommendedQueued = false;
        });
        if (!queued && _powerRecommendedQueuedGeneration == generation)
            _powerRecommendedQueued = false;
    }
}

