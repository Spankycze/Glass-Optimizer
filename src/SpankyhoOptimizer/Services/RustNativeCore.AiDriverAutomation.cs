using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiDriverAutomationAbi = 0x000D4D00;
    private static int _aiDriverAutomationAbi = -1;

    private static bool AiDriverAutomationAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiDriverAutomationAbi < 0)
                _aiDriverAutomationAbi = Version >= AiDriverAutomationAbi ? 1 : 0;
            return _aiDriverAutomationAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_should_release(
        byte managed, byte sleeping, byte originalIsDemand, byte kindIsDriver,
        byte hasLastChanged, long lastChangedTicks, long nowTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_eligible_start(int start);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_eligible_type(int serviceType);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_driver_observation_start(
        byte hasFirst, long firstTicks, byte firstKind,
        byte hasLast, long lastTicks, byte lastKind,
        long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_live_block_code(byte discovered, int liveStatus);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_mutation_block_code(
        byte installed, byte windowsOwned, int serviceType, int currentStart,
        byte attachedDevice, byte freshQuietEvidence);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_can_restore_attached(
        byte managed, byte sleeping, byte originalIsDemand, byte kindIsDriver,
        int currentStart, byte attached);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_driver_required_observation_ticks(int configuredSeconds);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_driver_ineligible_reason_code(int start);

    internal static bool TryAiDriverShouldRelease(
        bool managed, bool sleeping, bool originalIsDemand, bool kindIsDriver,
        DateTime? lastChangedUtc, DateTime nowUtc, out bool release)
    {
        release = false;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_should_release(
                (byte)(managed ? 1 : 0), (byte)(sleeping ? 1 : 0),
                (byte)(originalIsDemand ? 1 : 0), (byte)(kindIsDriver ? 1 : 0),
                (byte)(lastChangedUtc.HasValue ? 1 : 0),
                lastChangedUtc?.Ticks ?? 0, nowUtc.Ticks);
            if (verdict is < 0 or > 1)
                return false;
            release = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverEligibleStart(int start, out bool eligible)
    {
        eligible = false;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_eligible_start(start);
            if (verdict is < 0 or > 1)
                return false;
            eligible = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverEligibleType(int serviceType, out bool eligible)
    {
        eligible = false;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_eligible_type(serviceType);
            if (verdict is < 0 or > 1)
                return false;
            eligible = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverObservationStart(
        DateTime? firstUtc, DateTime? lastUtc, DateTime nowUtc, out DateTime start)
    {
        start = default;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            long ticks = spanky_ai_driver_observation_start(
                (byte)(firstUtc.HasValue ? 1 : 0), firstUtc?.Ticks ?? 0, (byte)(firstUtc?.Kind ?? 0),
                (byte)(lastUtc.HasValue ? 1 : 0), lastUtc?.Ticks ?? 0, (byte)(lastUtc?.Kind ?? 0),
                nowUtc.Ticks, (byte)nowUtc.Kind);
            if (ticks < 0)
                return false;
            start = nowUtc.Kind != DateTimeKind.Utc ||
                    !firstUtc.HasValue || firstUtc.Value.Kind != DateTimeKind.Utc ||
                    ticks != firstUtc.Value.Ticks
                ? nowUtc
                : firstUtc.Value;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverLiveBlockCode(bool discovered, int liveStatus, out int code)
    {
        code = -1;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_live_block_code((byte)(discovered ? 1 : 0), liveStatus);
            if (verdict is < 0 or > 2)
                return false;
            code = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverMutationBlockCode(
        bool installed, bool windowsOwned, int serviceType, int currentStart,
        bool attachedDevice, bool freshQuietEvidence, out int code)
    {
        code = -1;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_mutation_block_code(
                (byte)(installed ? 1 : 0), (byte)(windowsOwned ? 1 : 0), serviceType, currentStart,
                (byte)(attachedDevice ? 1 : 0), (byte)(freshQuietEvidence ? 1 : 0));
            if (verdict is < 0 or > 6)
                return false;
            code = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverCanRestoreAttached(
        bool managed, bool sleeping, bool originalIsDemand, bool kindIsDriver,
        int currentStart, bool attached, out bool restore)
    {
        restore = false;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_can_restore_attached(
                (byte)(managed ? 1 : 0), (byte)(sleeping ? 1 : 0),
                (byte)(originalIsDemand ? 1 : 0), (byte)(kindIsDriver ? 1 : 0),
                currentStart, (byte)(attached ? 1 : 0));
            if (verdict is < 0 or > 1)
                return false;
            restore = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverRequiredObservation(int configuredSeconds, out TimeSpan required)
    {
        required = default;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            long ticks = spanky_ai_driver_required_observation_ticks(configuredSeconds);
            if (ticks is < 18_000_000_000 or > 36_000_000_000)
                return false;
            required = TimeSpan.FromTicks(ticks);
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDriverIneligibleReasonCode(int start, out int code)
    {
        code = -1;
        if (!AiDriverAutomationAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_driver_ineligible_reason_code(start);
            if (verdict is < 1 or > 5)
                return false;
            code = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiDriverAutomationAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
