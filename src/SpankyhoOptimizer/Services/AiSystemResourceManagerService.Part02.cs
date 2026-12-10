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


}
