using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{
    // Security-sensitive service ownership/dependency cache ages by elapsed
    // monotonic time, not by mutable Windows/NTP wall-clock timestamps.
    private readonly Dictionary<string, (long CollectedStamp, bool Value)> _boolProbeCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static AiSystemRuntimeConfig LoadConfig()
    {
        lock (SnapshotGate)
        {
            try
            {
                FileMetadataStamp stamp = ConfigMetadata.Read();
                if (!stamp.Exists)
                {
                    // Initial startup may use the documented defaults. If a
                    // previously loaded config VANISHES, do not silently
                    // recreate it with automatic Windows changes enabled.
                    if (CachedConfig is not null)
                        return AiRuntimeScopePolicy.Sanitize(CachedConfig with { Enabled = false });
                    AiSystemRuntimeConfig defaults = AiRuntimeScopePolicy.Sanitize(new AiSystemRuntimeConfig());
                    SaveConfig(defaults);
                    return defaults;
                }

                if (CachedConfig != null && stamp == CachedConfigStamp)
                    return AiRuntimeScopePolicy.Sanitize(CachedConfig);

                // On a changed config snapshot, decode UTF-8 directly while
                // retaining legacy BOM support and existing sanitize/fallback.
                AiSystemRuntimeConfig loaded =
                    ObservedJsonSnapshotCache<AiSystemRuntimeConfig>.ReadSnapshotFromFile(ConfigPath)
                    ?? new AiSystemRuntimeConfig();
                AiSystemRuntimeConfig sanitized = AiRuntimeScopePolicy.Sanitize(loaded);
                if (!Equals(loaded, sanitized))
                {
                    SaveConfig(sanitized);
                    return sanitized;
                }

                CachedConfig = sanitized;
                CachedConfigStamp = stamp;
                return sanitized;
            }
            catch
            {
                // A corrupt/locked config is UNKNOWN, not permission to
                // re-enable automation. Preserve the known scope switches
                // for display, but refuse automatic actions until recovered.
                return AiRuntimeScopePolicy.Sanitize(
                    (CachedConfig ?? new AiSystemRuntimeConfig()) with { Enabled = false });
            }
        }
    }

    // Serialize AI setting writes across updated GUI / RuntimeHost instances.
    // Lock order is always SnapshotGate -> config file lease. LoadConfig's
    // first-run SaveConfig call follows the same order (Monitor is reentrant).
    private static FileStream AcquireConfigWriteLease()
    {
        Directory.CreateDirectory(StateDirectory);
        try
        {
            return new FileStream(ConfigPath + ".lease", FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                "Nastavení AI právě ukládá jiná instance. Zkus to znovu.", ex);
        }
    }

    private static void WriteConfigUnderLease(AiSystemRuntimeConfig config)
    {
        // Different unique temp files also protect against old app instances
        // which do not yet participate in the new config write lease.
        string temp = ConfigPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            AtomicFileService.WriteDurableTemp(temp,
                JsonSerializer.SerializeToUtf8Bytes(config, IndentedJsonOptions));
            File.Move(temp, ConfigPath, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp); // Only our own GUID-named staging file.
        }
        AiSystemRuntimeConfig verified =
            ObservedJsonSnapshotCache<AiSystemRuntimeConfig>.ReadSnapshotFromFile(ConfigPath)
            ?? throw new InvalidDataException("Zápis AI nastavení nebylo možné ověřit.");
        if (verified != config)
            throw new InvalidDataException("Uložené nastavení AI neodpovídá požadovaným volbám.");
        CachedConfig = config;
        CachedConfigStamp = ConfigMetadata.Read();
    }

    public static void SaveConfig(AiSystemRuntimeConfig config)
    {
        AiSystemRuntimeConfig sanitized = AiRuntimeScopePolicy.Sanitize(config);
        lock (SnapshotGate)
        {
            using FileStream lease = AcquireConfigWriteLease();
            WriteConfigUnderLease(sanitized);
        }
    }

    // Change one AI scope without overwriting unrelated switches that
    // another updated instance saved milliseconds earlier. Re-read the
    // actual file while holding the write lease, not the metadata cache.
    public static AiSystemRuntimeConfig UpdateConfig(
        Func<AiSystemRuntimeConfig, AiSystemRuntimeConfig> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (SnapshotGate)
        {
            using FileStream lease = AcquireConfigWriteLease();
            AiSystemRuntimeConfig current;
            if (File.Exists(ConfigPath))
            {
                current = ObservedJsonSnapshotCache<AiSystemRuntimeConfig>
                    .ReadSnapshotFromFile(ConfigPath)
                    ?? throw new InvalidDataException("Uložené nastavení AI je neplatné.");
                current = AiRuntimeScopePolicy.Sanitize(current);
            }
            else
            {
                // Only an untouched first-run config may use defaults.
                // A vanished previously cached config is not consent to
                // re-enable automation scopes the user turned off.
                if (CachedConfig != null)
                    throw new InvalidDataException(
                        "Uložené nastavení AI zmizelo; změna byla zablokována.");
                current = AiRuntimeScopePolicy.Sanitize(new AiSystemRuntimeConfig());
            }
            AiSystemRuntimeConfig updated = AiRuntimeScopePolicy.Sanitize(
                change(current) ?? throw new InvalidOperationException(
                    "Změna konfigurace AI nevrátila platný stav."));
            if (updated == current)
            {
                CachedConfig = current;
                CachedConfigStamp = ConfigMetadata.Read();
                return current;
            }
            WriteConfigUnderLease(updated);
            return updated;
        }
    }

    public static AiSystemRuntimeHealth? ReadHealth()
    {
        lock (SnapshotGate)
        {
            try
            {
                FileMetadataStamp stamp = HealthMetadata.Read();
                if (CachedHealth != null && stamp == CachedHealthStamp)
                    return CachedHealth;

                CachedHealth = stamp.Exists
                    ? ObservedJsonSnapshotCache<AiSystemRuntimeHealth>.ReadSnapshotFromFile(HealthPath)
                    : null;
                CachedHealthStamp = stamp;
                return CachedHealth;
            }
            catch { return CachedHealth; }
        }
    }

    public static IReadOnlyList<AiSystemRuntimeItemState> ReadItems()
    {
        lock (SnapshotGate)
        {
            try
            {
                FileMetadataStamp stamp = ItemsMetadata.Read();
                if (CachedItems != null && stamp == CachedItemsStamp)
                    return CachedItems;
                // A malformed ownership file is still invalid on every GUI
                // refresh. Cache the failure by metadata stamp instead of
                // reparsing the same large broken JSON repeatedly.
                if (CachedItemsRejected &&
                    AiJournalSnapshotReadPolicy.CanReuseRejected(
                        CachedRejectedItemsStamp, stamp,
                        CachedRejectedItemsReadUtc, DateTime.UtcNow))
                    return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();

                if (!stamp.Exists)
                {
                    CachedItems = Array.Empty<AiSystemRuntimeItemState>();
                    CachedItemsStamp = stamp;
                    CachedItemsRejected = false;
                    return CachedItems;
                }

                // The UI must not publish malformed/duplicate ownership rows
                // after the FanAgent has independently failed closed. Retain
                // its last known good cache, never cache the invalid file.
                // Guard by the already cached metadata before allocating a
                // potentially oversized JSON string for display.
                if (!AiJournalSnapshotReadPolicy.TryReadStable(
                        ItemStatePath, ItemsMetadata, stamp,
                        out AiSystemRuntimeItemState[] rows,
                        out FileMetadataStamp accepted))
                {
                    CachedRejectedItemsStamp = accepted;
                    CachedRejectedItemsReadUtc = DateTime.UtcNow;
                    CachedItemsRejected = true;
                    return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();
                }
                CachedItems = rows;
                CachedItemsStamp = accepted;
                CachedItemsRejected = false;
                return CachedItems;
            }
            catch
            {
                return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();
            }
        }
    }

    public static IReadOnlyList<AiSystemActionHistoryEntry> ReadActionHistory()
    {
        lock (ActionHistoryGate)
        {
            try
            {
                FileMetadataStamp stamp = ActionHistoryMetadata.Read();
                if (CachedActionHistory != null && stamp == CachedActionHistoryStamp)
                    return CachedActionHistory;

                CachedActionHistory = stamp.Exists
                    ? ReadActionHistoryFile()
                    : Array.Empty<AiSystemActionHistoryEntry>();
                CachedActionHistoryStamp = stamp;
                return CachedActionHistory;
            }
            catch
            {
                return CachedActionHistory ?? Array.Empty<AiSystemActionHistoryEntry>();
            }
        }
    }

    private static AiSystemActionHistoryEntry[] ReadActionHistoryFile() =>
        DecodeActionHistoryBytes(File.ReadAllBytes(ActionHistoryPath));

    // Use the SAME atomic file snapshot for legacy Unicode as for UTF-8.
    // File.ReadAllText here reopened the journal after File.ReadAllBytes,
    // doubling legacy disk I/O and risking a mixed-generation read.
    internal static AiSystemActionHistoryEntry[] DecodeActionHistoryBytes(
        byte[] bytes)
    {
        if (RustNativeCore.TryAiResourceClassifyBom(bytes, out int bomKind))
        {
            return bomKind switch
            {
                4 => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    new UTF32Encoding(bigEndian: false, byteOrderMark: false)
                        .GetString(bytes, 4, bytes.Length - 4)) ??
                    Array.Empty<AiSystemActionHistoryEntry>(),
                5 => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    new UTF32Encoding(bigEndian: true, byteOrderMark: false)
                        .GetString(bytes, 4, bytes.Length - 4)) ??
                    Array.Empty<AiSystemActionHistoryEntry>(),
                2 => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)) ??
                    Array.Empty<AiSystemActionHistoryEntry>(),
                3 => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)) ??
                    Array.Empty<AiSystemActionHistoryEntry>(),
                1 => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    bytes.AsSpan(3)) ?? Array.Empty<AiSystemActionHistoryEntry>(),
                _ => JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                    bytes.AsSpan(0)) ?? Array.Empty<AiSystemActionHistoryEntry>(),
            };
        }

        // Check four-byte Unicode BOMs before two-byte UTF-16 (FF FE is
        // also the beginning of a UTF-32 LE BOM).
        if (bytes.Length >= 4 &&
            bytes[0] == 0xFF && bytes[1] == 0xFE &&
            bytes[2] == 0x00 && bytes[3] == 0x00)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                new UTF32Encoding(bigEndian: false, byteOrderMark: false)
                    .GetString(bytes, 4, bytes.Length - 4)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 4 &&
            bytes[0] == 0x00 && bytes[1] == 0x00 &&
            bytes[2] == 0xFE && bytes[3] == 0xFF)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                new UTF32Encoding(bigEndian: true, byteOrderMark: false)
                    .GetString(bytes, 4, bytes.Length - 4)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        int start = bytes.Length >= 3 &&
            bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
                ? 3 : 0;
        return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
            bytes.AsSpan(start)) ?? Array.Empty<AiSystemActionHistoryEntry>();
    }
}
