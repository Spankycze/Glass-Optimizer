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

    public static FanProfile LoadPhase()
    {
        try
        {
            lock (ProfileCacheGate)
            {
                FileMetadataStamp info = ProfileMetadata.Read();
                if (!info.Exists)
                {
                    _cachedProfile = Default;
                    _cachedProfileWriteUtc = DateTime.MinValue;
                    _cachedProfileLength = -1;
                    return _cachedProfile;
                }
                DateTime writeUtc = info.LastWriteUtc;
                long length = info.Length;

                if (_cachedProfile != null &&
                    _cachedProfileWriteUtc == writeUtc &&
                    _cachedProfileLength == length)
                {
                    return _cachedProfile;
                }

                using var profileStream = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                FanProfile? profile = JsonSerializer.Deserialize(profileStream,
                    FanAgentCompactJsonContext.Default.FanProfile);
                _cachedProfile = profile == null ? Default : Normalize(profile);
                _cachedProfileWriteUtc = writeUtc;
                _cachedProfileLength = length;
                return _cachedProfile;
            }
        }
        catch
        {
            lock (ProfileCacheGate)
                return _cachedProfile ?? Default;
        }
    }
}

