using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    public static UserFeatureProfile LoadPhase()
    {
        lock (Gate)
        {
            // The UI and RuntimeHost are separate processes. A permanently
            // cached trusted profile would miss a freshly saved KEEP choice
            // until restart. FileInfo.Refresh detects atomic replacements
            // without a watcher, timer or full JSON parse on every tick.
            FileMetadataStamp stamp = ProfileMetadata.Read();
            // A failed native file-ID probe cannot establish that an external
            // KEEP update was not missed. Deny until a later healthy read.
            if (!HasVerifiableProfileIdentity(stamp))
            {
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            if (CanReuseProfileCache(Cache, stamp, CacheStamp, CacheStableInvalid))
                return Cache!;

            // Check disappearance BEFORE legacy migration. Otherwise an old
            // legacy JSON could silently replace a recently deleted current
            // profile and resurrect stale KEEP choices as trusted state.
            if (!stamp.Exists && HadSavedProfile)
            {
                CacheStamp = stamp;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            try { EnsureMigrated(); }
            catch (InvalidOperationException)
            {
                // A broken legacy profile is NOT equivalent to an unused
                // first-run computer. Keep original data and deny writes.
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            stamp = ProfileMetadata.Read();
            if (stamp.Exists) HadSavedProfile = true;
            if (!HasVerifiableProfileIdentity(stamp))
            {
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }

            UserFeatureProfile fresh = ReadProfileFromPath(FilePath, out bool stableInvalid);
            FileMetadataStamp afterRead = ProfileMetadata.Read();
            if (!HasVerifiableProfileIdentity(afterRead) ||
                stamp != afterRead)
            {
                // The other process replaced the file DURING our read.
                // Retry on the next tick rather than caching mixed evidence.
                CacheStamp = default;
                CacheStableInvalid = false;
                return Cache = UntrustedProfile();
            }
            CacheStamp = stamp;
            CacheStableInvalid = stableInvalid;
            return Cache = fresh;
        }
    }
}

