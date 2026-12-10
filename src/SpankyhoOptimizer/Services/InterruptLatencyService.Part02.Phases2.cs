using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class InterruptLatencyService
{

    private static bool TryReadAffinityNativePhase(
        string basePath, out int? policy, out string mask, out bool explicitMask)
    {
        policy = null;
        mask = "Driver / Windows default";
        explicitMask = false;
        var snapshot = RustNativeCore.TryReadRegistryValues(
            RegistryHive.LocalMachine, RegistryView.Default,
            basePath + @"\Affinity Policy", AffinityValueNames);
        if (snapshot is null) return false;
        if (!snapshot.Value.KeyPresent) return true;

        var policyValue = snapshot.Value.Values[0];
        if (policyValue.Present)
            policy = Convert.ToInt32(policyValue.Value);

        var maskValue = snapshot.Value.Values[1];
        if (maskValue.Present)
        {
            if (maskValue.Value is byte[] bytes && bytes.Length > 0)
            {
                explicitMask = true;
                mask = "0x" + string.Concat(bytes.Reverse().Select(x => x.ToString("X2")));
            }
            else
            {
                string text = Convert.ToString(maskValue.Value) ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    explicitMask = true;
                    mask = text;
                }
            }
        }
        return true;
    }
}

