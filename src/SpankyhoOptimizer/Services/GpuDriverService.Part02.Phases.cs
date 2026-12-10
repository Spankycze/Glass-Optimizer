using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Management;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{

    public static async Task<string?> ReconcilePendingExostenzaAsyncPhase(CancellationToken token = default)
    {
        try
        {
            if (!File.Exists(ExostenzaCleanupMarkerPath)) return null;
            string[] lines = await File.ReadAllLinesAsync(ExostenzaCleanupMarkerPath, token).ConfigureAwait(false);
            string version = lines.Length > 0 ? lines[0].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(version)) return null;
            if (IsKnownGpuInstallerRunning()) return $"Instaluje se Exostenza {version}";

            DateTime markedUtc = DateTime.MinValue;
            if (lines.Length > 1)
                _ = DateTime.TryParse(lines[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out markedUtc);
            if (markedUtc != DateTime.MinValue &&
                DateTime.UtcNow - markedUtc.ToUniversalTime() < TimeSpan.FromSeconds(20))
                return $"Čekám na potvrzení Exostenza {version}";

            InvalidateDetectionCache();
            var gpu = await DetectPrimaryGpuAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (gpu == null) return $"Exostenza {version}: driver stav nelze ověřit";

            if (string.Equals(gpu.DisplayVersion, version, StringComparison.OrdinalIgnoreCase))
            {
                CleanupExostenzaCache(version, removeCurrentVersion: true);
                try { File.Delete(ExostenzaCleanupMarkerPath); } catch { }
                LogService.Info("drivers", $"EXOSTENZA_INSTALL_VERIFIED version={version}");
                return $"Exostenza {version} nainstalována a ověřena";
            }

            if (markedUtc != DateTime.MinValue &&
                DateTime.UtcNow - markedUtc.ToUniversalTime() > TimeSpan.FromMinutes(10))
            {
                LogService.Info("drivers", $"EXOSTENZA_INSTALL_NOT_CONFIRMED expected={version} actual={gpu.DisplayVersion}");
                try { File.Delete(ExostenzaCleanupMarkerPath); } catch { }
                return $"Exostenza {version} nebyla potvrzena • aktuálně {gpu.DisplayVersion} • lze zkusit instalaci znovu";
            }

            return $"Čekám na potvrzení Exostenza {version} • aktuálně {gpu.DisplayVersion}";
        }
        catch (Exception ex)
        {
            LogService.Error("drivers", "Exostenza pending reconciliation failed", ex);
            return "Exostenza stav nelze ověřit";
        }
    }
}

