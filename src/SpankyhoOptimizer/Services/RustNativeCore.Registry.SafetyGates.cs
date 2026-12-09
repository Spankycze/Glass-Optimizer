using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint PrivilegedGateAbi = 0x000D3B00;

    internal static bool TryReadPrivilegedExecutableAllowed(string? file, out bool allowed)
        => ReadToolVerdict(PrivilegedGateAbi, file, spanky_privileged_executable_allowed, out allowed);

    internal static bool TryReadPrivilegedArgumentsAllowed(
        string? executable,
        string? arguments,
        out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < PrivilegedGateAbi
            || executable is null || arguments is null
            || executable.Contains('\0') || arguments.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_privileged_arguments_allowed(executable, arguments);
            if (verdict < 0) return false;
            allowed = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The Default Guard table decides whether a documented registry override is
    // bad enough to revert, whether reverting deletes the value, and whether the
    // group needs an administrator. Each answer gates a machine registry write
    // or an elevated repair request, so the core answers when it is certain and
    // declines a rule name it does not carry or a number that is not the
    // canonical decimal a REG_DWORD is rendered as; the managed rule decides
    // those, exactly as it did before the table moved.
    private const uint DefaultGuardAbi = 0x000D3C00;

    internal static bool TryReadDefaultGuardRestoresByRemoving(string? name, out bool removes)
        => ReadToolVerdict(DefaultGuardAbi, name, spanky_default_guard_restores_by_removing, out removes);

    internal static bool TryReadDefaultGuardNeedsAdministrator(string? group, out bool elevated)
        => ReadToolVerdict(DefaultGuardAbi, group, spanky_default_guard_needs_administrator, out elevated);

    internal static bool TryReadDefaultGuardExpectedKind(string? name, out int kind)
    {
        kind = -1;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0'))
            return false;
        try
        {
            int answer = spanky_default_guard_expected_kind(name);
            if (answer < 0) return false;
            kind = answer;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A null `value` here is a real observation - the guarded value is absent -
    // so it is marshalled as a null pointer rather than filtered out.
    internal static bool TryReadDefaultGuardShouldRestore(
        string? name,
        int kind,
        string? value,
        out bool restore)
    {
        restore = false;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0')
            || (value is not null && value.Contains('\0')))
            return false;
        try
        {
            int verdict = spanky_default_guard_should_restore(name, kind, value);
            if (verdict < 0) return false;
            restore = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Which worker action needs an elevated process, which one the host
    // dispatches at all, and which service identity the AI resource manager
    // must never touch: three lists whose answer decides a privilege or blocks
    // a machine mutation. The core answers a name it can read as ASCII, where
    // ignoring case is arithmetic and cannot differ between the engines;
    // anything else, and any name holding a NUL that a C string cannot carry,
    // is decided by the managed lists as before. Adding an action to a table
    // changes an answer, not just a signature, so the gate sits at the version
    // that admitted it: an older core says "not privileged, not handled" and
    // would start the mutation in the controller instead of the worker.
    private const uint WorkerActionTablesAbi = 0x000D8200;

    internal static bool TryReadWorkerActionRequiresElevation(string? action, out bool elevated)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_requires_elevation, out elevated);

    internal static bool TryReadWorkerActionIsHandled(string? action, out bool handled)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_is_handled, out handled);

    internal static bool TryReadAiServiceIsCritical(string? name, out bool critical)
        => ReadToolVerdict(WorkerActionTablesAbi, name, spanky_ai_service_is_critical, out critical);

    // Six guard rules over text the caller already holds: which archive member
    // may be extracted and which entry type may reach the file system, which
    // service name may get a receipt, which task folder the scheduler may be
    // pointed at, and what origin an installer and an upstream snapshot may
    // come from. Unlike the list membership above, no rule on the path that
    // accepts reads a case table or a Unicode category, so the core answers the
    // whole text; only the archive rule compares ignore-case, and it answers
    // just ASCII plus the three superscript digits the rule itself names. A NUL,
    // which a C string cannot carry, and text the reader cannot take in whole
    // stay with the managed rule.
    private const uint TextGuardRulesAbi = 0x000D3E00;
    private const uint ExtractedArchiveTreeAbi = 0x000D7400;

    internal static bool TryValidateExtractedArchiveTree(string root, out int verdict)
    {
        verdict = -1;
        if (!IsAvailable || Version < ExtractedArchiveTreeAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;
        try
        {
            verdict = spanky_validate_extracted_archive_tree(root);
            return verdict is >= 0 and <= 5;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadArchiveEntryPartsAreSafe(string? entry, out bool safe)
        => ReadToolVerdict(TextGuardRulesAbi, entry, spanky_archive_entry_parts_are_safe, out safe);

    internal static bool TryReadArchiveListingIsPlain(string? listing, out bool plain)
        => ReadToolVerdict(TextGuardRulesAbi, listing, spanky_archive_listing_types_are_plain, out plain);

    internal static bool TryReadServiceStartNameIsValid(string? name, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, name, spanky_service_start_name_is_valid, out valid);

    internal static bool TryReadTaskPathIsValid(string? path, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, path, spanky_task_path_is_valid, out valid);

    internal static bool TryReadInstallerUrlIsOfficial(string? url, out bool official)
        => ReadToolVerdict(TextGuardRulesAbi, url, spanky_release_installer_url_is_official, out official);

    internal static bool TryReadGitCommitIsCanonical(string? commit, out bool canonical)
        => ReadToolVerdict(TextGuardRulesAbi, commit, spanky_git_commit_is_canonical, out canonical);

    // Three name tables stand in front of a delete: the caches the temporary
    // sweep must never remove, the components the running build has retired and
    // the two directory names the startup cleanup may read as its own. Membership
    // is a per-unit ignore-case compare, and above U+007F the managed comparison
    // and the core's single-unit fold are not the same rule - a long s and a
    // dotless i are the measured examples - so the core declines any name holding
    // such a unit and the managed table decides it. Because every entry is ASCII
    // and no non-ASCII unit folds onto an ASCII one, the decline never withholds a
    // match; the probe sweeps the units these tables actually use to show that.
    private const uint ProtectedNamesAbi = 0x000D3F00;

    internal static bool TryReadTempCacheDirectoryIsProtected(string? name, out bool isProtected)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_temp_cache_directory_is_protected, out isProtected);

    internal static bool TryReadServiceComponentIsRetired(string? name, out bool retired)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_service_component_is_retired, out retired);

    internal static bool TryReadLegacyRootNameIsRecognized(string? name, out bool recognized)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_legacy_root_name_is_recognized, out recognized);

    // Three tier tables stand in front of a switch-off: the task path prefixes
    // that must stay enabled, the service names that are critical or tied to a
    // feature, and the sections the automatic tuner may only read. The core
    // answers these instead of declining non-ASCII text because every entry is
    // ASCII and no managed ignore-case comparer folds a unit at or above U+0080
    // onto an ASCII one - so above that limit both engines find no match, and
    // the probe sweeps the units of these tables to show it. The Czech reason
    // that goes with a tier stays with the caller.
    private const uint SafetyTiersAbi = 0x000D4000;

    internal static bool TryReadTaskPathSafetyLevel(string? path, out int level)
        => ReadToolTier(SafetyTiersAbi, path, spanky_task_path_safety_level, out level);

    internal static bool TryReadServiceNameSafetyLevel(string? name, out int level)
        => ReadToolTier(SafetyTiersAbi, name, spanky_service_name_safety_level, out level);

    internal static bool TryReadAiTweakSectionIsManual(string? section, string? group, out bool manual)
    {
        manual = false;
        if (!IsAvailable || Version < SafetyTiersAbi
            || section is null || group is null
            || section.Contains('\0') || group.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_ai_tweak_section_is_manual(section, group);
            if (verdict < 0) return false;
            manual = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAiTweakIdIsOwned(string? id, out bool owned)
        => ReadToolVerdict(SafetyTiersAbi, id, spanky_ai_tweak_id_is_owned, out owned);

    // Four arguments a machine write is handed: which bus a device id may name
    // before `pnputil /remove-device` runs, which manifest may be verified
    // before its asset is downloaded and run, which startup entry belongs to a
    // launcher whose enabled state is about to be written, and which card the
    // driver helper may be offered to. Every needle these rules search for is
    // ASCII, and the measured fact behind them is that the running ignore-case
    // comparer never folds a unit at or above U+0080 onto an ASCII one - so an
    // accented device name or a Czech path is answered here, not declined. A
    // line feed inside a process name would be read as the end of that name, a
}
