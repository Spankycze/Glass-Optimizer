using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryThirdPartyIsSameStartupSlot(
        string? sourceKind,
        bool isCurrentUser,
        int rowView,
        int ownerView,
        string? rowName,
        string? ownerName,
        string? rowRunPath,
        string? ownerRunPath,
        out bool isSame)
    {
        isSame = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_same_startup_slot(
                sourceKind,
                (byte)(isCurrentUser ? 1 : 0),
                rowView,
                ownerView,
                rowName,
                ownerName,
                rowRunPath,
                ownerRunPath);
            if (rc is not (0 or 1))
                return false;
            isSame = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyValidateStartupCommitIdentity(
        bool enabled,
        bool isCurrentUser,
        int view,
        string? runPath,
        string? name,
        string? entryId,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_validate_startup_commit_identity(
                (byte)(enabled ? 1 : 0),
                (byte)(isCurrentUser ? 1 : 0),
                view,
                runPath,
                name,
                entryId);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyValidateStartupRestoreIdentity(
        bool ownerIsStartup,
        bool ownerOriginalEnabled,
        bool entryEnabled,
        bool entryIsCurrentUser,
        int entryView,
        int ownerView,
        string? ownerRunPath,
        string? entryRunPath,
        string? ownerName,
        string? entryName,
        string? ownerCommand,
        string? entryCommand,
        string? ownerId,
        string? entryId,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_validate_startup_restore_identity(
                (byte)(ownerIsStartup ? 1 : 0),
                (byte)(ownerOriginalEnabled ? 1 : 0),
                (byte)(entryEnabled ? 1 : 0),
                (byte)(entryIsCurrentUser ? 1 : 0),
                entryView,
                ownerView,
                ownerRunPath,
                entryRunPath,
                ownerName,
                entryName,
                ownerCommand,
                entryCommand,
                ownerId,
                entryId);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyHasValidOwnerTelemetry(
        ThirdPartyOwnerTelemetryNativeInput input,
        out bool valid)
    {
        valid = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_has_valid_owner_telemetry(ref input);
            if (rc is not (0 or 1))
                return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyHasJournalStampChanged(
        bool knownExists,
        long knownLength,
        DateTime knownWriteUtc,
        bool currentExists,
        long currentLength,
        DateTime currentWriteUtc,
        out bool changed)
    {
        changed = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_has_journal_stamp_changed(
                (byte)(knownExists ? 1 : 0),
                knownLength,
                knownWriteUtc.Ticks,
                (byte)(currentExists ? 1 : 0),
                currentLength,
                currentWriteUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            changed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyCanReplaceJournalStamp(
        bool stampKnown,
        bool oldExists,
        long oldLength,
        DateTime oldUtc,
        bool diskExists,
        long diskLength,
        DateTime diskUtc,
        out bool canReplace)
    {
        canReplace = false;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_can_replace_journal_stamp(
                (byte)(stampKnown ? 1 : 0),
                (byte)(oldExists ? 1 : 0),
                oldLength,
                oldUtc.Ticks,
                (byte)(diskExists ? 1 : 0),
                diskLength,
                diskUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            canReplace = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyIsJournalMetadataProbeDue(
        DateTime lastProbeUtc,
        DateTime nowUtc,
        out bool isDue)
    {
        isDue = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_is_journal_metadata_probe_due(
                lastProbeUtc.Ticks, (byte)lastProbeUtc.Kind, nowUtc.Ticks);
            if (rc is not (0 or 1))
                return false;
            isDue = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyMissingJournalRequiresFailClosed(
        bool stampKnown,
        bool previousFileExists,
        int activeOwners,
        int activeReferences,
        out bool failClosed)
    {
        failClosed = true;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_missing_journal_requires_fail_closed(
                (byte)(stampKnown ? 1 : 0),
                (byte)(previousFileExists ? 1 : 0),
                activeOwners,
                activeReferences);
            if (rc is not (0 or 1))
                return false;
            failClosed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryThirdPartyFeedbackPruneAction(
        DateTime updatedUtc,
        DateTime nowUtc,
        bool isOwned,
        bool isReferenced,
        out int action)
    {
        action = ThirdPartyFeedbackPruneKeep;
        if (!ThirdPartyIdleExtAvailable)
            return false;
        try
        {
            int rc = spanky_third_party_feedback_prune_action(
                updatedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(isOwned ? 1 : 0),
                (byte)(isReferenced ? 1 : 0));
            if (rc is < 0 or > 2)
                return false;
            action = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { _thirdPartyIdleExtAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
