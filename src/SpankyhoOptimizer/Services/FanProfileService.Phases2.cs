using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    public static FanAgentHealth? ReadHealthStatusPhase()
    {
        try
        {
            lock (HealthCacheGate)
            {
                FileMetadataStamp info = HealthMetadata.Read();
                if (!info.Exists)
                {
                    _cachedHealth = null;
                    _cachedHealthWriteUtc = DateTime.MinValue;
                    _cachedHealthLength = -1;
                    return null;
                }
                if (_cachedHealth != null &&
                    _cachedHealthWriteUtc == info.LastWriteUtc &&
                    _cachedHealthLength == info.Length)
                {
                    return _cachedHealth;
                }

                using var healthStream = new FileStream(AgentHealthPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _cachedHealth = JsonSerializer.Deserialize(healthStream,
                    FanAgentCompactJsonContext.Default.FanAgentHealth);
                _cachedHealthWriteUtc = info.LastWriteUtc;
                _cachedHealthLength = info.Length;
                return _cachedHealth;
            }
        }
        catch
        {
            lock (HealthCacheGate)
                return _cachedHealth;
        }
    }
}

