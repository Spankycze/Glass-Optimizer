using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;
using Windows.UI;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(bool Handled, (Border Surface, StackPanel ModeRow, ComboBox EffectBox) RgbUi, long ShellUiMs, long PreviewUiMs, System.Diagnostics.Stopwatch Perf)> LoadLianLiShellPhaseAsync(Grid host, bool enabled, FanProfile profile, CancellationToken token, int generation)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return (true, default, 0, 0, null!);

        var perf = System.Diagnostics.Stopwatch.StartNew();
        var rgbUi = BuildRgbStudioSurface(enabled, profile);
        long shellUiMs = perf.ElapsedMilliseconds;

        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return (true, default, 0, 0, null!);

        host.Children.Clear();
        host.Children.Add(rgbUi.Surface);

        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return (true, default, 0, 0, null!);

        var previewPerf = System.Diagnostics.Stopwatch.StartNew();
        if (_lianLiRgbPreview != null)
            _lianLiRgbPreview.Child = BuildFanRingPreview();
        long previewUiMs = previewPerf.ElapsedMilliseconds;
        return (false, rgbUi, shellUiMs, previewUiMs, perf);
    }

    private async Task<(bool Handled, long TileUiMs, long MaxBatchUiMs)> LoadLianLiTilesPhaseAsync(Grid host, bool enabled, CancellationToken token, int generation, (Border Surface, StackPanel ModeRow, ComboBox EffectBox) rgbUi)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return (true, 0, 0);

        const int batchSize = 2;
        long maxBatchUiMs = 0;
        long tileUiMs = 0;
        var batchPerf = System.Diagnostics.Stopwatch.StartNew();

        for (int i = 0; i < LianLiEffects.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
                return (true, tileUiMs, maxBatchUiMs);

            int index = i;
            LianLiEffect effect = LianLiEffects[i];
            var tile = new Button
            {
                Tag = index,
                MinWidth = 118,
                Height = 68,
                Padding = new Thickness(8),
                IsEnabled = enabled
            };
            var tileBody = new StackPanel { Spacing = 5 };
            tileBody.Children.Add(new Border
            {
                Height = 20,
                CornerRadius = new CornerRadius(5),
                Background = BuildEffectGradient(
                    effect.PreviewA,
                    effect.PreviewB)
            });
            tileBody.Children.Add(new TextBlock
            {
                Text = effect.Name,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            tile.Content = tileBody;
            tile.Click += (_, _) => rgbUi.EffectBox.SelectedIndex = index;
            rgbUi.ModeRow.Children.Add(tile);

            if ((i + 1) % batchSize == 0)
            {
                long batchMs = batchPerf.ElapsedMilliseconds;
                tileUiMs += batchMs;
                maxBatchUiMs = Math.Max(maxBatchUiMs, batchMs);
                batchPerf.Restart();
                await Task.Yield();
            }
        }

        long tailBatchMs = batchPerf.ElapsedMilliseconds;
        tileUiMs += tailBatchMs;
        maxBatchUiMs = Math.Max(maxBatchUiMs, tailBatchMs);
        return (false, tileUiMs, maxBatchUiMs);
    }
}

