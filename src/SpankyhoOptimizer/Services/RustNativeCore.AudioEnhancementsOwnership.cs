using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AudioEnhancementsOwnershipAbi = 0x000D5800;
    private static int _audioEnhancementsOwnershipAbi = -1;

    private const int AudioNeedsNewEndpointSnapshot = 0;
    private const int AudioSelectApply = 1;
    private const int AudioSelectApplyForNewCapture = 2;
    private const int AudioSelectRestore = 3;

    private static bool AudioEnhancementsOwnershipAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_audioEnhancementsOwnershipAbi < 0)
                _audioEnhancementsOwnershipAbi =
                    Version >= AudioEnhancementsOwnershipAbi ? 1 : 0;
            return _audioEnhancementsOwnershipAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_audio_owned_decision(
        int operation, byte a, int b, byte c, int d, byte e);

    private static bool TryAudioOwnedDecision(
        int operation, byte a, int b, byte c, int d, byte e, out int decision)
    {
        decision = -1;
        if (!AudioEnhancementsOwnershipAvailable)
            return false;
        try
        {
            int result = spanky_audio_owned_decision(operation, a, b, c, d, e);
            if (result is < 0 or > 2)
                return false;
            decision = result;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _audioEnhancementsOwnershipAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAudioNeedsNewEndpointSnapshot(
        bool isAlreadyRecorded, bool propertyExists, int currentValue, out bool needed)
    {
        needed = false;
        if (!TryAudioOwnedDecision(
                AudioNeedsNewEndpointSnapshot,
                (byte)(isAlreadyRecorded ? 1 : 0), 0,
                (byte)(propertyExists ? 1 : 0), currentValue, 0,
                out int result) || result is not (0 or 1))
            return false;
        needed = result == 1;
        return true;
    }

    internal static bool TryAudioSelectApply(
        bool originallyExisted, int originalValue, bool currentlyExisted, int currentValue,
        out AudioOwnedWriteDecision decision)
    {
        decision = AudioOwnedWriteDecision.Conflict;
        return TryAudioOwnedDecision(
            AudioSelectApply,
            (byte)(originallyExisted ? 1 : 0), originalValue,
            (byte)(currentlyExisted ? 1 : 0), currentValue, 0,
            out int result) && result is 0 or 1 or 2 &&
            (decision = (AudioOwnedWriteDecision)result) is
                AudioOwnedWriteDecision.Apply or
                AudioOwnedWriteDecision.AlreadyApplied or
                AudioOwnedWriteDecision.Conflict;
    }

    internal static bool TryAudioSelectApplyForNewCapture(
        bool originallyExisted, int originalValue, bool currentlyExisted, int currentValue,
        out AudioOwnedWriteDecision decision)
    {
        decision = AudioOwnedWriteDecision.Conflict;
        return TryAudioOwnedDecision(
            AudioSelectApplyForNewCapture,
            (byte)(originallyExisted ? 1 : 0), originalValue,
            (byte)(currentlyExisted ? 1 : 0), currentValue, 0,
            out int result) && result is 0 or 1 or 2 &&
            (decision = (AudioOwnedWriteDecision)result) is
                AudioOwnedWriteDecision.Apply or
                AudioOwnedWriteDecision.AlreadyApplied or
                AudioOwnedWriteDecision.Conflict;
    }

    internal static bool TryAudioSelectRestore(
        bool currentlyExisted, bool isDword, int currentValue,
        out AudioOwnedRestoreDecision decision)
    {
        decision = AudioOwnedRestoreDecision.LeaveExternalChange;
        return TryAudioOwnedDecision(
            AudioSelectRestore,
            (byte)(currentlyExisted ? 1 : 0), 0, 0, currentValue,
            (byte)(isDword ? 1 : 0),
            out int result) && result is 0 or 1 &&
            (decision = (AudioOwnedRestoreDecision)result) is
                AudioOwnedRestoreDecision.RestoreOriginal or
                AudioOwnedRestoreDecision.LeaveExternalChange;
    }
}
