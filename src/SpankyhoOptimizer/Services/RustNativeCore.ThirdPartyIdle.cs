using System;
using System.Runtime.InteropServices;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    // ABI 0x000D1300. No managed decision fallback: admissions fail closed,
    // while unknown ownership/presence keeps recovery and journal reads alive.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_third_party_startup(
        [MarshalAs(UnmanagedType.LPWStr)] string? app, uint appLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength,
        in char executable, uint executableLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? source, uint sourceLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath, uint runPathLength,
        byte enabled, byte canToggle, byte currentUser, byte fullyQualified);

    internal static bool ThirdPartyCanManageStartup(string? canonicalApp, StartupEntry entry,
        ReadOnlySpan<char> executable, bool fullyQualified)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            return spanky_ai_third_party_startup(canonicalApp, (uint)(canonicalApp?.Length ?? 0),
                entry.Name, (uint)(entry.Name?.Length ?? 0), in MemoryMarshal.GetReference(executable), (uint)executable.Length,
                entry.SourceKind, (uint)(entry.SourceKind?.Length ?? 0), entry.RunPath, (uint)(entry.RunPath?.Length ?? 0),
                (byte)(entry.Enabled ? 1 : 0), (byte)(entry.CanToggle ? 1 : 0),
                (byte)(entry.Hive == Microsoft.Win32.RegistryHive.CurrentUser ? 1 : 0),
                (byte)(fullyQualified ? 1 : 0)) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_touch(byte untrusted, byte featuresPresent,
        [MarshalAs(UnmanagedType.LPWStr)] string? app, uint appLength);

    internal static bool ThirdPartyMayTouchApp(UserFeatureProfile profile, string? app)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_touch((byte)(profile.IsUntrusted ? 1 : 0),
            (byte)(profile.KeepFeatures != null ? 1 : 0), app, (uint)(app?.Length ?? 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_keep_hold(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, uint kindLength,
        byte enabled, byte servicesEnabled, byte tasksEnabled, long applied, byte appliedKind, long now);

    internal static bool ThirdPartyMayKeepOwnedHold(string? kind, bool enabled, bool servicesEnabled,
        bool tasksEnabled, DateTime applied, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_keep_hold(kind, (uint)(kind?.Length ?? 0),
            (byte)(enabled ? 1 : 0), (byte)(servicesEnabled ? 1 : 0), (byte)(tasksEnabled ? 1 : 0),
            applied.Ticks, (byte)applied.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_continuous(long previous, byte previousKind, long now);

    internal static bool ThirdPartyIsContinuousObservation(DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_continuous(previous.Ticks, (byte)previous.Kind, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_recovery_due(int ownedCount, long previous, byte previousKind, long now);

    internal static bool ThirdPartyIsOwnedRecoveryProbeDue(int ownedCount, DateTime previous, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_third_party_recovery_due(ownedCount, previous.Ticks, (byte)previous.Kind, now.Ticks) != 0; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_accumulate(byte enabled, byte trusted);

    internal static bool ThirdPartyCanAccumulateIdleEvidence(bool enabled, bool trusted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_accumulate((byte)(enabled ? 1 : 0), (byte)(trusted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_observe_reference(byte enabled, byte services, byte trusted);

    internal static bool ThirdPartyMayObserveReference(bool enabled, bool services, bool trusted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_third_party_observe_reference((byte)(enabled ? 1 : 0), (byte)(services ? 1 : 0), (byte)(trusted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_third_party_throttle_disabled(byte enabled, int ownedCount,
        int referenceCount, long previous, byte previousKind, long now);


}
