using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInfoService
{

    private static string GetNetworkPhase()
    {
        lock (NetworkSummaryLock)
        {
            if (_networkSummary != null && DateTime.UtcNow - _networkSummaryAt < NetworkSummaryTtl)
                return _networkSummary;

            try
            {
                var adapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
                if (adapters == null)
                {
                    _networkSummary = "Síť neuvedena";
                    _networkSummaryAt = DateTime.UtcNow;
                    return _networkSummary;
                }
                var activeAdapters = adapters.Where(x => x.Status == 1 && x.Type != 24 && x.Type != 131).ToArray();
                if (activeAdapters.Length == 0)
                    _networkSummary = "Síť odpojena";
                else
                {
                    var nic = activeAdapters[0];
                    double mbps = nic.Speed > 0 ? nic.Speed / 1_000_000d : 0;
                    _networkSummary = mbps > 0 ? $"{nic.Name} • {mbps:0} Mb/s" : nic.Name;
                }
            }
            catch
            {
                _networkSummary = "Síť neuvedena";
            }

            _networkSummaryAt = DateTime.UtcNow;
            return _networkSummary;
        }
    }
}

