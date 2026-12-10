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

    private void BuildFanRpmAiSmart(FanRpmSurfaceState state, bool enabled, FanProfile profile)
    {
        var aiSmart = new ToggleSwitch
        {
            Header = "AI Smart Runtime",
            OffContent = "Vypnuto",
            OnContent = "Zapnuto",
            IsOn = profile.AiSmartRuntimeEnabled,
            IsEnabled = enabled
        };
        NormalizeToggleAppearance(aiSmart);
        bool aiSmartSuppress = false;
        aiSmart.Toggled += (_, _) =>
        {
            if (aiSmartSuppress || !aiSmart.IsEnabled) return;
            int actionGeneration = _navigationGeneration;
            bool requested = aiSmart.IsOn;
            SafeTaskService.Forget(ApplyAiSmartAsync(), "fan", "Verified AI Smart Runtime toggle");

            async Task ApplyAiSmartAsync()
            {
                aiSmart.IsEnabled = false;
                try
                {
                    // Detection is USB enumeration and the profile change is durable
                    // file IO, so both run off the UI thread. The await here has no
                    // ConfigureAwait(false) on purpose: once the method yields without
                    // the context, every later write below loses it too, and the toggle,
                    // status line and dialog are DispatcherObjects. The AUTO 65 handler
                    // beside this one dispatches for the same reason.
                    await Task.Run(async () =>
                    {
                        await EnsureLianLiSupportedAsync(_windowLifetimeCts.Token).ConfigureAwait(false);
                        FanProfile current = FanProfileService.Load();
                        FanProfileService.Save(current with { AiSmartRuntimeEnabled = requested });
                        FanProfile persisted = FanProfileService.Load();
                        if (persisted.AiSmartRuntimeEnabled != requested)
                            throw new InvalidOperationException($"AI Smart Runtime read-back nesouhlasí. Požadováno={requested}, skutečnost={persisted.AiSmartRuntimeEnabled}.");

                        if (requested)
                            FanProfileService.StartAgentIfNeeded();
                    }, _windowLifetimeCts.Token);

                    if (actionGeneration == _navigationGeneration && _section == "lianli" && aiSmart.Parent != null)
                        SetFanStatus(
                            requested
                                ? "AI Smart Runtime aktivní • lokální predikce, anomaly detection, smart fan/power"
                                : "AI Smart Runtime vypnutý • klasická AUTO65/power pravidla zůstávají",
                            true);
                    LogService.Info("fan", $"AI_SMART_TOGGLE_OK requested={requested}");
                }
                catch (Exception ex)
                {
                    bool actual = FanProfileService.Load().AiSmartRuntimeEnabled;
                    if (actionGeneration == _navigationGeneration && _section == "lianli" && aiSmart.Parent != null)
                    {
                        aiSmartSuppress = true;
                        try { aiSmart.IsOn = actual; }
                        finally { aiSmartSuppress = false; }
                    }
                    LogService.Error("fan", $"AI_SMART_TOGGLE_FAIL requested={requested} actual={actual}", ex);
                    await ShowMessageAsync("AI Smart Runtime", ex.Message);
                }
                finally
                {
                    if (actionGeneration == _navigationGeneration && _section == "lianli" && aiSmart.Parent != null)
                        aiSmart.IsEnabled = enabled;
                }
            }
        };
        state.Body.Children.Add(aiSmart);
    }
}

