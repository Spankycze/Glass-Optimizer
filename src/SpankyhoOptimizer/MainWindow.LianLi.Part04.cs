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
    private async Task LoadLianLiRgbStudioDeferredAsync(
        Grid host,
        bool enabled,
        FanProfile profile,
        CancellationToken token,
        int generation)
    {
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return;

        var perf = System.Diagnostics.Stopwatch.StartNew();
        var rgbUi = BuildRgbStudioSurface(enabled, profile);
        long shellUiMs = perf.ElapsedMilliseconds;

        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return;

        host.Children.Clear();
        host.Children.Add(rgbUi.Surface);

        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return;

        var previewPerf = System.Diagnostics.Stopwatch.StartNew();
        if (_lianLiRgbPreview != null)
            _lianLiRgbPreview.Child = BuildFanRingPreview();
        long previewUiMs = previewPerf.ElapsedMilliseconds;

        await Task.Yield();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
            return;

        const int batchSize = 2;
        long maxBatchUiMs = 0;
        long tileUiMs = 0;
        var batchPerf = System.Diagnostics.Stopwatch.StartNew();

        for (int i = 0; i < LianLiEffects.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "lianli" || !ContentStack.Children.Contains(host))
                return;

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
        long totalMs = perf.ElapsedMilliseconds;

        LogService.Info(
            "performance",
            $"LIANLI_RGB_BATCHED shellUiMs={shellUiMs} previewUiMs={previewUiMs} tileUiMs={tileUiMs} maxBatchUiMs={maxBatchUiMs} totalMs={totalMs} effects={LianLiEffects.Length}");
        // Only a finished render may survive a cached reattach; an aborted one
        // leaves the "načítám" placeholder or half the effect tiles behind.
        _lianLiRgbStudioRendered = true;
        SafeTaskService.Forget(
            RunRgbPreviewLoopAsync(token, generation),
            "lianli",
            "Fan RGB preview animation");
    }

    private Border BuildFanDashboard(bool present, CpuTemperatureService.CpuTemperatureSample temp)
    {
        var body = new StackPanel { Spacing = 12 };

        _lianLiStatus = new TextBlock
        {
            Text = present
                ? "Připojeno • Lian Li UNI FAN SL-Infinity • Direct HID"
                : "Lian Li controller 0CF2:A102 nebyl nalezen.",
            Foreground = present ? SuccessBrush() : WarningBrush(),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(_lianLiStatus);

        var cards = new Grid { ColumnSpacing = 10 };
        for (int i = 0; i < 4; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());

        cards.Children.Add(BuildFanMetricCard("CONTROLLER", present ? "ONLINE" : "OFFLINE", "USB 0CF2:A102", 0));
        cards.Children.Add(BuildFanMetricCard("RPM RANGE", "500–2100", "bezpečný rozsah", 1));

        var cpuStack = new StackPanel { Spacing = 2 };
        cpuStack.Children.Add(new TextBlock { Text = "CPU TEMP", FontSize = 10.5, CharacterSpacing = 95, Foreground = AccentBrush() });
        _lianLiCpuTempText = new TextBlock
        {
            Text = temp.Celsius.HasValue ? $"{temp.Celsius.Value:0.0} °C" : "N/A",
            FontSize = 25,
            FontWeight = FontWeights.Bold,
            Foreground = temp.Celsius.HasValue ? TextPrimaryBrush() : WarningBrush()
        };
        _lianLiCpuSensorText = new TextBlock
        {
            Text = temp.Celsius.HasValue ? temp.Sensor : "CPU senzor nedostupný",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        cpuStack.Children.Add(_lianLiCpuTempText);
        cpuStack.Children.Add(_lianLiCpuSensorText);

        var cpuCard = new Border
        {
            Padding = new Thickness(13, 10, 13, 10),
            CornerRadius = new CornerRadius(11),
            Background = _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            Child = cpuStack
        };
        Grid.SetColumn(cpuCard, 2);
        cards.Children.Add(cpuCard);
        cards.Children.Add(BuildFanMetricCard("MAX FAN", "2100 RPM", "SL-Infinity profil", 3));
        body.Children.Add(cards);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var refresh = new Button { Content = "Obnovit zařízení" };
        ApplyPillButtonAppearance(refresh);
        refresh.Click += (_, _) => SafeTaskService.Forget(RefreshLianLiStatusAsync(_navigationGeneration), "lianli", "Refresh fan controller");
        footer.Children.Add(refresh);
        _lianLiAgentStatusText = new TextBlock
        {
            Text = "Fan Agent: načítám stav…",
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        footer.Children.Add(_lianLiAgentStatusText);
        body.Children.Add(footer);

        return BuildSectionSurface("usb", "Ventilátory", "SL-Infinity • RPM • CPU teplota • RGB Studio • bez L-Connect", body);
    }

    private Border BuildFanMetricCard(string label, string value, string sub, int column)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 10.5, CharacterSpacing = 95, Foreground = AccentBrush() });
        stack.Children.Add(new TextBlock { Text = value, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = TextPrimaryBrush() });
        stack.Children.Add(new TextBlock { Text = sub, FontSize = 10.5, Foreground = TextSecondaryBrush(), TextTrimming = TextTrimming.CharacterEllipsis });

        var card = new Border
        {
            Padding = new Thickness(13, 10, 13, 10),
            CornerRadius = new CornerRadius(11),
            Background = _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(1),
            Child = stack
        };
        Grid.SetColumn(card, column);
        return card;
    }
}
