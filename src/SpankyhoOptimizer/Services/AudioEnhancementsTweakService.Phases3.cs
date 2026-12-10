using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static List<string> EnumerateEndpointsPhase(CancellationToken token)
    {
        var endpoints = new List<string>();
        foreach (string rootPath in new[] { Render, Capture })
        {
            token.ThrowIfCancellationRequested();
            using var root = Registry.LocalMachine.OpenSubKey(rootPath);
            if (root == null) continue;
            foreach (string id in root.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                string endpoint = rootPath + @"\" + id + @"\FxProperties";
                if (!AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(endpoint))
                    continue;
                // Otevře se z už drženého audio rootu: jeden segment cesty na endpoint
                // místo opakovaného procházení HKLM pro každý z nich.
                using var properties = root.OpenSubKey(id + @"\FxProperties");
                if (properties != null) endpoints.Add(endpoint);
            }
        }
        return endpoints;
    }
}
