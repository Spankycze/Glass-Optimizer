using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunPreferenceBitmaskParitySmokePhase(System.Collections.Generic.List<UserFeatureProfile> profiles)
    {
        for (int i = 0; i < Definitions.Length; i++)
        {
            Def def = Definitions[i];
            if (def.PreferenceSlot != i ||
                !PreferenceTokenBits.TryGetValue(
                    def.KeepPreferenceKey.ToUpperInvariant(), out ulong keep) ||
                keep != 1UL << i ||
                !PreferenceTokenBits.TryGetValue(
                    def.UnusedPreferenceKey.ToUpperInvariant(), out ulong unused) ||
                unused != 1UL << (i + Definitions.Length))
                return false;
            profiles.Add(new(
                new[] { def.UnusedPreferenceKey, def.KeepPreferenceKey,
                    def.KeepPreferenceKey.ToUpperInvariant(), "misc" },
                DateTime.UtcNow));
            profiles.Add(new(
                new[] { def.UnusedPreferenceKey }, DateTime.UtcNow));
        }

        foreach (UserFeatureProfile profile in profiles)
        {
            ulong flags = ReadPreferenceFlags(profile);
            foreach (Def def in Definitions)
            {
                var expected = GetPreference(profile, def);
                if (GetPreference(flags, def) != expected ||
                    GetPreference(flags, profile, def.Key) != expected ||
                    GetPreference(flags, profile, def.Key.ToUpperInvariant()) != expected)
                    return false;
            }
            foreach (string unknown in new[] {
                "unknown-app", "firefox", "NOT-MANAGED" })
                if (GetPreference(flags, profile, unknown) !=
                    GetPreference(profile, unknown))
                    return false;
        }
        return true;
    }
}
