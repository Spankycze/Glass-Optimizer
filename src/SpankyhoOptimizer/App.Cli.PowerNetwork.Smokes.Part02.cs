using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunNicCapabilitySmokeAsync(string[] cli)
    {
            try
            {
                PerformanceProfilesService.InvalidateNicCache();
                NativeNicTuningService.PrewarmReadScope();
                NativeNicTuningService.ValidateProviderReadStateClassificationForSmoke();
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var caps = await PerformanceProfilesService.GetNicCapabilitiesAsync(cts.Token);
                sw.Stop();
                string adapter = caps.TryGetValue("Adapter", out var adapterName) ? adapterName : string.Empty;
                if (string.IsNullOrWhiteSpace(adapter))
                    throw new InvalidOperationException("NIC capability smoke nenašel aktivní adaptér.");
                foreach (string key in new[] { "Interrupt Moderation", "Flow Control", "Packet Coalescing", "RSS", "RSC", "Selective Suspend" })
                    if (!caps.ContainsKey(key))
                        throw new InvalidOperationException("NIC capability smoke chybí položka: " + key);

                LogService.Info("nic", $"NIC_CAPABILITY_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} adapter={adapter} interrupt={caps["Interrupt Moderation"]} flow={caps["Flow Control"]} packet={caps["Packet Coalescing"]} rss={caps["RSS"]} rsc={caps["RSC"]} selective={caps["Selective Suspend"]}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("nic", "NIC_CAPABILITY_SMOKE_FAIL", ex);
                Environment.Exit(63);
            }
            return true;
    }

    private async Task<bool> RunNicSmokeAsync(string[] cli)
    {
            await RunBackendSmokeAsync("NIC", 42, PerformanceProfilesService.ApplyNicPerformanceProfileAsync);
            return true;
    }
}

