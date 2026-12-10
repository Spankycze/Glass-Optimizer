using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    private static void ReadStartupFolder(List<StartupEntry> result, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
        string disabledFolder = Path.Combine(folder, "SpankyhoDisabled");

        void AddFiles(string sourceFolder, bool enabled)
        {
            if (!Directory.Exists(sourceFolder)) return;
            foreach (string file in Directory.EnumerateFiles(sourceFolder))
            {
                // Explorer folder metadata is not a startup command.
                if (Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;
                string name = Path.GetFileNameWithoutExtension(file);
                result.Add(new StartupEntry(
                    $"folder|{file}", name, file, RegistryHive.CurrentUser, folder, enabled,
                    PublisherOfExecutable(file), file, "StartupFolder", file, true));
            }
        }

        AddFiles(folder, true);
        AddFiles(disabledFolder, false);
    }

    // Read a direct absolute executable target even if it no longer exists:
    // dropping a missing path here made old Spotify/Notion/launcher Run entries
    // invisible to StartupRowViewModel.IsOrphaned and the Startup hero count.
    // Relative/PATH commands and shell wrappers are intentionally unknown,
    // not marked orphaned because their resolution requires a process shell.
    private static string? ExecutableOf(string command)
    {
        // The native scan substitutes the environment block and finds the
        // executable boundary over the same code units this text is sliced from;
        // it abstains for a command carrying a NUL or a unit the two whitespace
        // and case models could read differently.
        string? candidate = RustNativeCore.TryReadStartupExecutable(command, out string native)
            ? (native.Length == 0 ? null : native)
            : ScanExecutableText(command);
        if (candidate is null) return null;

        // Do not resolve relative executable names or UNC paths with blocking
        // network file probes on the UI thread; a direct local absolute EXE is
        // the only file whose missing status we can report with confidence.
        try
        {
            if (!Path.IsPathFullyQualified(candidate) ||
                !string.Equals(Path.GetExtension(candidate), ".exe", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(@"\\", StringComparison.Ordinal))
                return null;
        }
        catch (ArgumentException) { return null; }
        return candidate;
    }

    private static string? ScanExecutableText(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        string expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string candidate;
        if (expanded.StartsWith('"'))
        {
            int closing = expanded.IndexOf('"', 1);
            if (closing <= 1 || (closing + 1 < expanded.Length &&
                !char.IsWhiteSpace(expanded[closing + 1])))
                return null;
            candidate = expanded[1..closing];
        }
        else
        {
            // Windows Run commands sometimes contain unquoted Program Files
            // paths followed by arguments. Find the actual .exe boundary
            // instead of truncating the path at its first space.
            int ending = 0;
            do
            {
                ending = expanded.IndexOf(".exe", ending, StringComparison.OrdinalIgnoreCase);
                if (ending < 0) return null;
                int after = ending + 4;
                if (after == expanded.Length || char.IsWhiteSpace(expanded[after]))
                {
                    candidate = expanded[..after];
                    break;
                }
                ending = after;
            } while (true);
        }
        return candidate;
    }

    internal static string RunOrphanedRegistryCommandSmoke()
    {
        string missing = Path.Combine(Path.GetTempPath(), "Spanky Missing Startup " + Guid.NewGuid().ToString("N"), "Notion.exe");
        string quoted = $"\"{missing}\" --processStart Notion.exe";
        string bare = $"{missing} --processStart";
        if (File.Exists(missing) ||
            ExecutableOf(quoted) != missing ||
            ExecutableOf(bare) != missing ||
            ExecutableOf($"\"{missing}\"") != missing ||
            ExecutableOf(missing + ".bak") != null ||
            ExecutableOf("notion.exe --processStart") != null ||
            ExecutableOf($"cmd.exe /c \"{missing}\"") != null ||
            ExecutableOf($"\"{missing}\"bad-suffix") != null ||
            ExecutableOf(@"\\test-server\share\Missing.exe") != null ||
            ExecutableOf("") != null)
            throw new InvalidOperationException("Orphaned registry startup target was not parsed safely.");

        return "STARTUP_ORPHAN_REGISTRY_TARGET_OK quoted=true unquotedSpaces=true " +
            "missingPreserved=true relativeExcluded=true wrappersExcluded=true uncExcluded=true writes=0";
    }

    private static string PublisherOfExecutable(string? executable)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(executable)) return "Neznámý vydavatel";
            lock (CacheLock)
                if (PublisherCache.TryGetValue(executable, out var cached)) return cached;

            // The native read walks the same version resource the managed reader
            // parses, in one call instead of a marshalled string per field. A
            // missing CompanyName stays missing, so the wording below is shared.
            string publisher = RustNativeCore.TryGetVersionInfo(executable, out var version)
                ? version.CompanyName ?? "Neznámý vydavatel"
                : FileVersionInfo.GetVersionInfo(executable).CompanyName ?? "Neznámý vydavatel";
            lock (CacheLock) PublisherCache[executable] = publisher;
            return publisher;
        }
        catch { return "Neznámý vydavatel"; }
    }

    // The startup inventory / worker payload is NOT an authority for
    // arbitrary registry paths. Only actual Windows Run / RunOnce slots
    // enumerated by this service are legal. Fail closed before creating a
    // subkey, starting a worker, or moving any native startup value.
    internal static bool IsAdmissibleRegistryStartupMove(StartupEntry item) =>
        string.Equals(item.SourceKind, "Registry", StringComparison.OrdinalIgnoreCase) &&
        item.CanToggle &&
        !string.IsNullOrWhiteSpace(item.Name) &&
        !string.IsNullOrWhiteSpace(item.Command) &&
        item.Hive is RegistryHive.CurrentUser or RegistryHive.LocalMachine &&
        item.View is RegistryView.Registry32 or RegistryView.Registry64 &&
        RunPaths.Any(path => string.Equals(
            item.RunPath, path, StringComparison.OrdinalIgnoreCase));

    internal static bool IsMovableRegistryStartupValueKind(RegistryValueKind kind) =>
        kind is RegistryValueKind.String or RegistryValueKind.ExpandString;

    // The inventory is only a snapshot. A user or another program may change
    // a Run value before we move it. Never migrate an unexpected command:
    // such a move would mutate somebody else's startup preference.
    internal static bool MatchesExpectedRegistryCommand(
        object? currentValue, string expectedCommand) =>
        currentValue is string text &&
        string.Equals(text, expectedCommand, StringComparison.Ordinal);

    // Never remove an unowned destination during rollback. A failed native
    // SetValue may leave an independently-created target of the same command
    // and type; equality is NOT proof that our write succeeded. Only an
    // actually completed own target SetValue may authorize target cleanup,
    // and only when the original source is safely restored and still matches.
    internal static bool MayDeleteStartupRollbackTarget(
        bool targetWrittenByUs, bool sourceRestored, object? targetValue,
        RegistryValueKind targetKind, string originalCommand,
        RegistryValueKind originalKind) =>
        targetWrittenByUs && sourceRestored && targetKind == originalKind &&
        MatchesExpectedRegistryCommand(targetValue, originalCommand);

    // The inventory only offers direct files from the two actual Windows
    // startup folders. Never move an arbitrary path supplied by a stale UI
    // snapshot or a malformed worker payload outside that narrow scope.
    internal static bool IsExpectedStartupFolderSource(
        string? sourceId, string? runPath, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(sourceId) ||
            string.IsNullOrWhiteSpace(runPath) ||
            !Path.IsPathFullyQualified(sourceId) ||
            !Path.IsPathFullyQualified(runPath))
            return false;
        try
        {
            string root = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(runPath));
            string userStartup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Environment.GetFolderPath(Environment.SpecialFolder.Startup)));
            string commonStartup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)));
            if (!root.Equals(userStartup, StringComparison.OrdinalIgnoreCase) &&
                !root.Equals(commonStartup, StringComparison.OrdinalIgnoreCase))
                return false;

            string expectedParent = enabled
                ? root : Path.Combine(root, "SpankyhoDisabled");
            string? actualParent = Path.GetDirectoryName(Path.GetFullPath(sourceId));
            return !string.IsNullOrWhiteSpace(Path.GetFileName(sourceId)) &&
                !Path.GetFileName(sourceId).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) &&
                actualParent is not null &&
                actualParent.Equals(expectedParent, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // Registry Run value names are case-insensitive. A disabled entry and an
    // enabled entry can legitimately share a name; never replace the target.
    private static void RequireVacantRegistryTarget(IEnumerable<string> targetNames, string entryName)
    {
        // Registry value names are case-insensitive. Overwriting an existing
        // target here could destroy a distinct active startup command, and the
        // old rollback would then remove that unrelated target completely.
        if (targetNames.Contains(entryName, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Položku '{entryName}' nelze přesunout: cílový startup záznam se stejným názvem již existuje.");
    }

    // The first list-based collision check is a snapshot. A second
    // just-in-time read detects a value written by another process since
    // that enumeration, BEFORE any SetValue or rollback cleanup can occur.
    // This narrows the race; Registry does not offer an atomic move/CAS.
    internal static void RequireVacantRegistryTargetAtWrite(
        IEnumerable<string> targetNames, object? currentValue, string entryName)
    {
        RequireVacantRegistryTarget(targetNames, entryName);
        if (currentValue is not null)
            throw new InvalidOperationException(
                "Startup destination was populated after enumeration; move rejected.");
    }

    // DeleteValue(name, throwOnMissingValue:false) silently succeeds when
    // another process removed the value since the last readback. Such a
    // no-op must never mark sourceDeletedByUs and authorize resurrection.
    // A strict delete throws on missing; callers only mark own deletion
    // completed AFTER the injected native operation actually returns.
    internal static bool CompleteStrictStartupSourceDelete(
        Action<bool> deleteValue)
    {
        ArgumentNullException.ThrowIfNull(deleteValue);
        deleteValue(true);
        return true;
    }

    // Restoring a missing source when we have NOT successfully completed
    // our own DeleteValue would resurrect a startup item removed by the
    // user/another process. Only our completed delete authorizes rollback.
    internal static bool MayRecreateStartupSourceDuringRollback(
        bool sourceDeletedByUs, object? currentSource) =>
        sourceDeletedByUs && currentSource is null;
}
