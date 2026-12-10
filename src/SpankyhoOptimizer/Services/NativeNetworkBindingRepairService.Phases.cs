using System;
using System.Collections.Generic;
using System.Management;
using System.Net.NetworkInformation;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNetworkBindingRepairService
{

    internal static int EnableDisabledPhase(CancellationToken token, System.Collections.Generic.HashSet<string> active, System.Collections.Generic.List<(string Path, string Name, string Component)> changed)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(BindingNamespace, Query);
            using var results = searcher.Get();
            foreach (ManagementObject binding in results)
            {
                using (binding)
                {
                    token.ThrowIfCancellationRequested();
                    string name = binding["Name"]?.ToString() ?? string.Empty;
                    string component = binding["ComponentID"]?.ToString() ?? string.Empty;
                    if (binding["Enabled"] is not bool enabled ||
                        !RequiresRepair(name, component, enabled, active))
                        continue;

                    // Record before invocation: if the provider changes state and
                    // then throws, rollback must still restore the original state.
                    changed.Add((binding.Path.Path, name, component));
                    InvokeChecked(binding, "Enable");
                    binding.Get();
                    if (binding["Enabled"] is not bool verified || !verified)
                        throw new InvalidOperationException(
                            "Network binding enable read-back failed: " + name + ":" + component);
                }
            }
            return changed.Count;
        }
        catch (Exception original)
        {
            var failures = new List<Exception>();
            // Restore only bindings whose initial state was disabled.
            // Rollback is best-effort even when the caller was cancelled.
            for (int i = changed.Count - 1; i >= 0; --i)
            {
                var item = changed[i];
                try
                {
                    using var binding = new ManagementObject(item.Path);
                    binding.Get();
                    if (binding["Enabled"] is bool isEnabled && isEnabled)
                    {
                        InvokeChecked(binding, "Disable");
                        binding.Get();
                        if (binding["Enabled"] is not bool restored || restored)
                            throw new InvalidOperationException(
                                "Network binding rollback read-back failed: " +
                                item.Name + ":" + item.Component);
                    }
                }
                catch (Exception restoreError) { failures.Add(restoreError); }
            }
            if (failures.Count > 0)
            {
                failures.Insert(0, original);
                throw new AggregateException("Network binding repair and rollback failed.", failures);
            }
            throw;
        }
    }
}
