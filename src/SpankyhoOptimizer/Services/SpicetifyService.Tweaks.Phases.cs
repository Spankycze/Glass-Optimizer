using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SpicetifyService
{

    private static Dictionary<string, string> ReadConfigValuesPhase(System.Collections.Generic.Dictionary<string, string> result)
    {
        try
        {
            if (!File.Exists(ConfigFilePath)) return result;
            DateTime writeUtc = File.GetLastWriteTimeUtc(ConfigFilePath);
            lock (ConfigCacheLock)
            {
                if (_configCache != null && writeUtc == _configCacheWriteUtc)
                    return new Dictionary<string, string>(_configCache, StringComparer.OrdinalIgnoreCase);
            }
            foreach (string line in File.ReadLines(ConfigFilePath))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#') || trimmed.StartsWith('['))
                    continue;
                int equals = trimmed.IndexOf('=');
                if (equals <= 0) continue;
                string key = trimmed[..equals].Trim();
                string value = trimmed[(equals + 1)..].Trim();
                if (key.Length > 0) result[key] = value;
            }
            lock (ConfigCacheLock)
            {
                _configCache = new Dictionary<string, string>(result, StringComparer.OrdinalIgnoreCase);
                _configCacheWriteUtc = writeUtc;
            }
        }
        catch (Exception ex)
        {
            LogService.Error("spicetify", "Config read failed", ex);
        }
        return result;
    }
}
