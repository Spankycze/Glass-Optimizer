using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInsightService
{

    public static async Task<IReadOnlyDictionary<string, StartupInsight>> GetStartupInsightsAsyncPhase(
        IReadOnlyList<StartupEntry> items, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string fingerprint = ComputeStartupInsightFingerprint(items, out var fileStamps, token);
        if (_startupInsightCache != null && fingerprint == _startupInsightFingerprint && DateTime.UtcNow - _startupInsightCacheAt < TimeSpan.FromMinutes(2))
        {
            RememberStartupInsightUiSnapshot(items, _startupInsightCache);
            return _startupInsightCache;
        }

        await StartupInsightLoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_startupInsightCache != null && fingerprint == _startupInsightFingerprint && DateTime.UtcNow - _startupInsightCacheAt < TimeSpan.FromMinutes(2))
            {
                RememberStartupInsightUiSnapshot(items, _startupInsightCache);
                return _startupInsightCache;
            }

            var persisted = TryReadStartupInsightSnapshot();
            if (persisted != null && string.Equals(persisted.Fingerprint, fingerprint, StringComparison.Ordinal))
            {
                _startupInsightCache = persisted.Items;
                _startupInsightFingerprint = fingerprint;
                _startupInsightCacheAt = DateTime.UtcNow;
                RememberStartupInsightUiSnapshot(items, persisted.Items);
                return persisted.Items;
            }

            // Reuse timestamp probes from the fingerprint: no second File.Exists
            // per startup path, no LINQ distinct arrays, no duplicate cert reads.
            var signature = new Dictionary<string, (string Status, string Signer)>(
                fileStamps.Count, StringComparer.OrdinalIgnoreCase);
            DateTime nowUtc = DateTime.UtcNow;
            foreach (var pair in fileStamps)
            {
                token.ThrowIfCancellationRequested();
                if (pair.Value == 0) continue; // missing target, as before
                signature[pair.Key] = GetCachedStartupSignature(pair.Key, pair.Value,
                    StartupSignatureCache, StartupSignatureReader, nowUtc);
            }
            var map = new Dictionary<string, StartupInsight>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                string hay = (item.Name + " " + item.Command + " " + item.Publisher).ToLowerInvariant();
                bool protectedItem = hay.Contains("securityhealth") || hay.Contains("windows defender") ||
                    hay.Contains("audio service") || hay.Contains("rtkaud") || hay.Contains("synaptics") || hay.Contains("touchpad");
                string impact = EstimateImpact(hay, item.Enabled);
                string status = "Unknown", signer = string.Empty;
                if (item.FilePath != null && signature.TryGetValue(item.FilePath, out var sig)) { status = sig.Status; signer = sig.Signer; }
                string recommendation = protectedItem ? "Ponechat" : impact == "High" ? "Zakázat" : impact == "Medium" ? "Volitelné" : "Ponechat";
                string reason = protectedItem ? "Systémová/driver položka — Optimizer ji nedoporučuje vypínat."
                    : impact == "High" ? "Vyšší dopad na přihlášení; pokud aplikaci nepotřebuješ hned po startu, je vhodný kandidát k vypnutí."
                    : impact == "Medium" ? "Střední dopad; ponech podle toho, zda aplikaci používáš po každém přihlášení." : "Nízký dopad; není důvod ji vypínat jen kvůli výkonu.";
                map[item.Id] = new StartupInsight(item.Id, impact, status, signer, protectedItem, recommendation, reason);
            }
            _startupInsightCache = map;
            _startupInsightFingerprint = fingerprint;
            _startupInsightCacheAt = DateTime.UtcNow;
            RememberStartupInsightUiSnapshot(items, map);
            WriteStartupInsightSnapshot(new StartupInsightCachePayload(fingerprint, map));
            return map;
        }
        finally { StartupInsightLoadGate.Release(); }
    }
}

