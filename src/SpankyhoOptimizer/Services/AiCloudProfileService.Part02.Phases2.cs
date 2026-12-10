using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AiCloudProfileService
{

    private static AiCloudLocalStatus ReadLocalStatusPhase()
    {
        lock (StatusGate)
        {
            try
            {
                DateTime writeUtc = File.Exists(StatusPath)
                    ? File.GetLastWriteTimeUtc(StatusPath)
                    : DateTime.MinValue;
                if (CachedLocalStatus != null && writeUtc == CachedLocalStatusWriteUtc)
                    return CachedLocalStatus;

                // On a changed local status, reuse the established UTF-8
                // snapshot decoder (including legacy Unicode BOM support)
                // without materializing an intermediate JSON string.
                CachedLocalStatus = writeUtc != DateTime.MinValue
                    ? ObservedJsonSnapshotCache<AiCloudLocalStatus>.ReadSnapshotFromFile(StatusPath)
                      ?? new(null, 0, string.Empty)
                    : new(null, 0, string.Empty);
                CachedLocalStatusWriteUtc = writeUtc;
                return CachedLocalStatus;
            }
            catch (IOException)
            {
                return CachedLocalStatus ?? new(null, 0, string.Empty);
            }
            catch (UnauthorizedAccessException)
            {
                return CachedLocalStatus ?? new(null, 0, string.Empty);
            }
            catch (JsonException)
            {
                return CachedLocalStatus ?? new(null, 0, string.Empty);
            }
            catch (System.Security.SecurityException)
            {
                return CachedLocalStatus ?? new(null, 0, string.Empty);
            }
        }
    }
}

