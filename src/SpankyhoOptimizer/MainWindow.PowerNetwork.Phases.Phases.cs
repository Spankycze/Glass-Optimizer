using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<Stopwatch> RunPowerRenderWarmPhaseAsyncPhase(System.Diagnostics.Stopwatch sw)
    {
        await ShowSectionAsync("power");

        for (int i = 0; i < 40 && _powerActionsHost is not { Children.Count: >= 1 }; i++)
            await Task.Delay(25);
        if (_powerActionsHost is not { Children.Count: >= 1 })
            throw new InvalidOperationException("Power deferred Recommended action did not materialize after render.");

        for (int i = 0; i < 80 &&
             (_powerRecommendedSettings == null ||
              _powerRecommendedHost == null ||
              _powerRecommendedHost.Children.Count < _powerRecommendedSettings.Length); i++)
            await Task.Delay(25);

        int expectedRecommended = _powerRecommendedSettings?.Length ?? 0;
        int actualRecommended = _powerRecommendedHost?.Children.Count ?? 0;
        if (expectedRecommended <= 0 || actualRecommended != expectedRecommended ||
            _powerRecommendedRendered != expectedRecommended)
            throw new InvalidOperationException(
                $"Power Recommended render incomplete: expected={expectedRecommended} actual={actualRecommended} rendered={_powerRecommendedRendered}.");

        for (int i = 0; i < 80 &&
             (_powerAdvancedSettings == null ||
              _powerAdvancedHost == null ||
              _powerAdvancedHost.Children.Count < _powerAdvancedSettings.Length); i++)
            await Task.Delay(25);

        int expectedAdvanced = _powerAdvancedSettings?.Length ?? 0;
        int actualAdvanced = _powerAdvancedHost?.Children.Count ?? 0;
        if (expectedAdvanced <= 0 || actualAdvanced != expectedAdvanced ||
            _powerAdvancedRendered != expectedAdvanced)
            throw new InvalidOperationException(
                $"Power Advanced render incomplete: expected={expectedAdvanced} actual={actualAdvanced} rendered={_powerAdvancedRendered}.");
        return sw;
    }
}
