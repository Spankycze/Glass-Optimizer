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
    private TextBlock? _lianLiStatus;
    private TextBlock? _lianLiCpuTempText;
    private TextBlock? _lianLiCpuSensorText;
    private TextBlock? _lianLiTargetRpmText;
    private TextBlock? _lianLiAgentStatusText;
    private readonly TextBlock?[] _lianLiRpmTexts = new TextBlock?[4];
    private Border? _lianLiRgbPreview;
    private SolidColorBrush? _lianLiPreviewBrush;
    private string _lianLiPreviewA = "#5A00FF";
    private string _lianLiPreviewB = "#101020";
    private bool _lianLiPreviewAnimated;
    private int _lianLiPreviewPhase;
    private int _lianLiTelemetryGeneration = -1;
    private bool _lianLiRgbStudioRendered;
    private readonly SemaphoreSlim _lianLiActionGate = new(1, 1);

    private sealed record LianLiEffect(string Name, byte Mode, string Subtitle, string PreviewA, string PreviewB, bool Animated);

    private static readonly LianLiEffect[] LianLiEffects =
    {
        new("Static", 0x01, "Stálá barva", "#5A00FF", "#5A00FF", false),
        new("Breathing", 0x02, "Plynulé dýchání", "#5A00FF", "#151525", true),
        new("Rainbow Morph", 0x04, "Přelévání spektra", "#FF2070", "#20D9FF", true),
        new("Rainbow", 0x05, "Duhový tok", "#FF3D3D", "#20FF70", true),
        new("Staggered", 0x18, "Střídavý pohyb", "#7D4DFF", "#00E5FF", true),
        new("Tide", 0x1A, "Barevná vlna", "#20D9FF", "#5A00FF", true),
        new("Runway", 0x1C, "Běžící světlo", "#FFFFFF", "#5A00FF", true),
        new("Mixing", 0x1E, "Míchání barev", "#FF2070", "#2080FF", true),
        new("Stack", 0x20, "Skládání segmentů", "#5A00FF", "#20FF70", true),
        new("Stack Multi Color", 0x21, "Vícebarevný stack", "#FF2070", "#20FF70", true),
        new("Neon", 0x22, "Neonový přechod", "#00E5FF", "#FF20C8", true),
        new("Color Cycle", 0x23, "Cyklické barvy", "#FF9A20", "#20E0FF", true),
        new("Meteor", 0x24, "Meteor efekt", "#FFFFFF", "#5A00FF", true),
        new("Voice", 0x26, "Audio reactive", "#20FF70", "#5A00FF", true),
        new("Groove", 0x27, "Rytmický pohyb", "#FF2070", "#00E5FF", true),
        new("Render", 0x28, "Vícebarevný sweep", "#FF9A20", "#5A00FF", true),
        new("Tunnel", 0x29, "Tunelový efekt", "#00E5FF", "#151525", true),
        new("Meteor Merged", 0x2A, "Synchronně přes všechny kanály", "#FFFFFF", "#5A00FF", true),
        new("Runway Merged", 0x2B, "Synchronní chase", "#FF2070", "#2080FF", true),
        new("Tide Merged", 0x2C, "Synchronní vlna", "#20D9FF", "#5A00FF", true),
        new("Mixing Merged", 0x2D, "Synchronní blend", "#FF2070", "#20FF70", true),
        new("Stack Merged", 0x2E, "Synchronní rainbow stack", "#FF9A20", "#20E0FF", true)
    };
    private async Task BuildLianLiPageAsync(CancellationToken token)
    {
        int generation = _navigationGeneration;
        FanProfile profile = FanProfileService.Load();
        FanAgentHealth? initialHealth = FanProfileService.ReadHealthStatus();
        bool healthFresh =
            initialHealth != null &&
            DateTime.UtcNow - initialHealth.UpdatedUtc <= TimeSpan.FromSeconds(10);

        bool present;
        CpuTemperatureService.CpuTemperatureSample temp;

        if (healthFresh)
        {
            present = initialHealth!.HidOk;
            temp = new CpuTemperatureService.CpuTemperatureSample(
                initialHealth.CpuTempC,
                "Fan Agent telemetry",
                "CPU");
            LogService.Info(
                "performance",
                $"LIANLI_FAST_HEALTH_HIT ageMs={(DateTime.UtcNow - initialHealth.UpdatedUtc).TotalMilliseconds:0} hid={present}");
        }
        else
        {
            var infoTask = Task.Run(LianLiSlInfinityService.Detect, token);
            var tempTask = Task.Run(HardwareTelemetryBridgeService.ReadBestTemperature, token);
            await Task.WhenAll(infoTask, tempTask);
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "lianli") return;

            present = (await infoTask).Present;
            temp = await tempTask;
            LogService.Info("performance", "LIANLI_COLD_FALLBACK directDetect=true");
        }

        if (!present)
            return;

        var foregroundPerf = System.Diagnostics.Stopwatch.StartNew();
        ContentStack.Children.Add(BuildFanDashboard(present, temp));
        long dashboardUiMs = foregroundPerf.ElapsedMilliseconds;

        ContentStack.Children.Add(BuildFanRpmSurface(present, profile));
        long rpmUiMs = foregroundPerf.ElapsedMilliseconds - dashboardUiMs;

        LogService.Info(
            "performance",
            $"LIANLI_FOREGROUND_PARTS dashboardUiMs={dashboardUiMs} rpmUiMs={rpmUiMs}");

        var rgbHost = new Grid();
        rgbHost.Children.Add(new TextBlock
        {
            Text = "Načítám RGB Studio…",
            FontSize = 12,
            Foreground = TextSecondaryBrush(),
            Margin = new Thickness(2, 4, 2, 4)
        });
        ContentStack.Children.Add(rgbHost);
        _lianLiRgbHost = rgbHost;
        _lianLiRgbStudioRendered = false;

        SafeTaskService.Forget(RefreshLianLiStatusAsync(generation), "lianli", "Deferred fan controller refresh");
        StartFanTelemetry(token, generation);
        SafeTaskService.Forget(
            LoadLianLiRgbStudioDeferredAsync(rgbHost, present, profile, token, generation),
            "lianli",
            "Deferred RGB Studio render");
        CaptureLianLiPageCache();
    }

    private void StartFanTelemetry(CancellationToken token, int generation)
    {
        // One sampling loop per navigation; a cached reattach must not stack another.
        if (_lianLiTelemetryGeneration == generation)
            return;
        _lianLiTelemetryGeneration = generation;
        SafeTaskService.Forget(RunFanTelemetryLoopAsync(token, generation), "lianli", "Fan CPU temperature telemetry");
    }


}
