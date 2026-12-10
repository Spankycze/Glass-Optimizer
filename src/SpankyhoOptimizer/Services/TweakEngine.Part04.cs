using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{
    private static void ApplyDetectedState(TweakDefinition tweak, bool value, bool resetPending)
    {
        bool preserveUserEdit;
        TweakExecutionState nextState;
        if (RustNativeCore.TryTweakCoreClassifyDetectTransition(
            resetPending, tweak.IsLoaded, tweak.IsDirty, value,
            (int)tweak.ExecutionState, out int nativeState, out bool nativePreserve))
        {
            preserveUserEdit = nativePreserve;
            nextState = (TweakExecutionState)nativeState;
        }
        else
        {
            preserveUserEdit = !resetPending && tweak.IsLoaded && tweak.IsDirty;
            nextState = value && tweak.ExecutionState == TweakExecutionState.RequiresRestart
                ? TweakExecutionState.RequiresRestart
                : value ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
        }

        tweak.Current = value;
        if (!preserveUserEdit) tweak.Pending = value;
        tweak.Status = value ? "Aktivní" : "Výchozí / vypnuto";
        tweak.ExecutionState = nextState;
        tweak.IsLoaded = true;
        tweak.LastVerifiedUtc = DateTime.UtcNow;
        tweak.LastError = null;
    }

    private static void DetectRegistryHive(
        RegistryHive hive, TweakDefinition[] tweaks, HardwareSnapshot? hardwareSnapshot,
        CancellationToken token, bool resetPending)
    {
        RegistryKey baseKey;
        try { baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64); }
        catch (Exception ex)
        {
            foreach (var tweak in tweaks) InvalidateDetection(tweak, ex);
            return;
        }
        using (baseKey)
        foreach (var pathGroup in tweaks.GroupBy(x => x.RegistryPath!, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (pathGroup.Key.Contains('\0')) throw new ArgumentException("Registry cesta obsahuje neplatný znak.");
                using RegistryKey? key = baseKey.OpenSubKey(pathGroup.Key, writable: false);
                foreach (var tweak in pathGroup)
                {
                    token.ThrowIfCancellationRequested();
                    var compatibility = TweakCompatibilityService.CheckWithSnapshot(tweak, hardwareSnapshot);
                    if (!compatibility.Supported)
                    {
                        tweak.Status = "Nepodporováno • " + compatibility.Reason;
                        tweak.ExecutionState = TweakExecutionState.Unsupported;
                        tweak.IsLoaded = false; tweak.LastVerifiedUtc = null;
                        continue;
                    }
                    tweak.IsBusy = true;
                    try
                    {
                        if (tweak.RegistryValueName!.Contains('\0')) throw new ArgumentException("Název registry hodnoty obsahuje neplatný znak.");
                        object? raw = key?.GetValue(tweak.RegistryValueName!);
                        // The boxed return type already carries the registry
                        // kind: only a DWORD comes back as int, so a second
                        // query for GetValueKind asked the same key twice.
                        bool value = raw is int dword && dword == tweak.RegistryEnabledValue!.Value;
                        ApplyDetectedState(tweak, value, resetPending);
                    }
                    catch (Exception ex) { InvalidateDetection(tweak, ex); }
                    finally { tweak.IsBusy = false; }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { foreach (var tweak in pathGroup) InvalidateDetection(tweak, ex); }
        }
    }

    private static void InvalidateDetection(TweakDefinition tweak, Exception error)
    {
        tweak.IsLoaded = false;
        tweak.LastVerifiedUtc = null;
        bool isNotSupported = error is NotSupportedException;
        bool isElevation = !isNotSupported && IsElevationException(error);
        int kind = RustNativeCore.TryTweakCoreClassifyInvalidation(isNotSupported, isElevation, out int nativeKind)
            ? nativeKind
            : isNotSupported ? RustNativeCore.TweakCoreInvalidateUnsupported
            : isElevation ? RustNativeCore.TweakCoreInvalidateRequiresElevation
            : RustNativeCore.TweakCoreInvalidateFailed;

        if (kind == RustNativeCore.TweakCoreInvalidateUnsupported)
        {
            tweak.Status = "Nepodporováno • " + error.Message;
            tweak.ExecutionState = TweakExecutionState.Unsupported;
            tweak.LastError = null;
            return;
        }
        if (kind == RustNativeCore.TweakCoreInvalidateRequiresElevation)
        {
            tweak.Status = "Vyžaduje oprávnění správce";
            tweak.ExecutionState = TweakExecutionState.RequiresElevation;
            tweak.LastError = error.Message;
            LogService.Error("tweaks", "Detect " + tweak.Id, error);
            return;
        }
        tweak.Status = "Nelze zjistit";
        tweak.ExecutionState = TweakExecutionState.Failed;
        tweak.LastError = error.Message;
        LogService.Error("tweaks", "Detect " + tweak.Id, error);
    }

    private static bool IsElevationException(Exception ex)
    {
        bool authOrSec = ex is UnauthorizedAccessException or System.Security.SecurityException;
        var innerWin32 = ex.InnerException as System.ComponentModel.Win32Exception;
        if (RustNativeCore.TryTweakCoreIsElevationError(
            authOrSec, innerWin32 is not null, innerWin32?.NativeErrorCode ?? 0,
            ex.Message, out bool nativeElevation))
            return nativeElevation;

        return authOrSec ||
            innerWin32 is { NativeErrorCode: 1223 or 5 } ||
            ex.Message.Contains("UAC", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("oprávnění správce", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("Přístup byl odepřen", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task DetectOneAsync(
        TweakDefinition tweak, HardwareSnapshot? hardwareSnapshot,
        CancellationToken token, bool resetPending)
    {
        var compatibility = TweakCompatibilityService.CheckWithSnapshot(tweak, hardwareSnapshot);
        if (!compatibility.Supported)
        {
            tweak.Status = "Nepodporováno • " + compatibility.Reason;
            tweak.ExecutionState = TweakExecutionState.Unsupported;
            tweak.IsLoaded = false;
            tweak.LastVerifiedUtc = null;
            return;
        }
        tweak.IsBusy = true;
        try
        {
            bool value = await tweak.DetectAsync(token);
            // Evaluate at completion, not dispatch: the user can toggle a
            // visible row while an async native detection is in flight.
            ApplyDetectedState(tweak, value, resetPending);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            InvalidateDetection(tweak, ex);
        }
        finally { tweak.IsBusy = false; }
    }

    private static ApplyIntent[] CaptureApplyIntents(IEnumerable<TweakDefinition> tweaks) =>
        tweaks.Where(x => x.IsDirty)
            // Collapse the identical UI instance only; two distinct pending
            // definitions sharing an ID must reach preflight as a conflict.
            .Distinct()
            .Select(x => new ApplyIntent(x, x.Current, x.Pending)).ToArray();

    public Task<IReadOnlyList<string>> ApplyAsync(IEnumerable<TweakDefinition> tweaks, CancellationToken token = default)
    {
        ApplyIntent[] intents = CaptureApplyIntents(tweaks);
        return OperationCoordinator.RunExclusiveAsync<IReadOnlyList<string>>(
            "tweak-engine", ct => ApplyCoreAsync(intents, ct, null), TimeSpan.FromMinutes(15), token);
    }

    private static bool IntentStillCurrent(ApplyIntent intent)
    {
        if (RustNativeCore.TryTweakCoreApplyIntentIsCurrent(
            intent.Tweak.IsLoaded, intent.Tweak.IsBusy,
            intent.Tweak.Current, intent.Previous,
            intent.Tweak.Pending, intent.Expected, out bool nativeCurrent))
            return nativeCurrent;

        return intent.Tweak.IsLoaded && !intent.Tweak.IsBusy &&
            intent.Tweak.Current == intent.Previous &&
            intent.Tweak.Pending == intent.Expected &&
            intent.Previous != intent.Expected;
    }
}
