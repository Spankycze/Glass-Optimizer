using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{
    private static RegistryKey? OpenPreflightRead(string path)
    {
        try { return Registry.LocalMachine.OpenSubKey(path); }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException(
                "Windows odepřel čtení nastavení zvukového zařízení (" +
                DescribeEndpoint(path) + "). Změny ještě nezačaly.", ex);
        }
        catch (System.Security.SecurityException ex)
        {
            throw new UnauthorizedAccessException(
                "Windows chrání nastavení zvukového zařízení (" +
                DescribeEndpoint(path) + "). Změny ještě nezačaly.", ex);
        }
    }

    private static void PreflightWriteAccess(IEnumerable<OriginalValue> entries, CancellationToken token,
        IReadOnlySet<string>? freshlyCapturedPaths = null)
    {
        PreflightWriteAccessPhase(entries, token, freshlyCapturedPaths);
    }

    private static RegistryKey? OpenApplyWrite(string path)
    {
        try { return Registry.LocalMachine.OpenSubKey(path, writable: true); }
        catch (UnauthorizedAccessException ex)
        {
            throw new UnauthorizedAccessException(
                "Audio Enhancements: Windows odepřel zápis do nastavení zařízení (" +
                DescribeEndpoint(path) + "). Záznam obnovy zůstává zachován; " +
                "oprávnění výrobce ani Windows se nemění.", ex);
        }
        catch (System.Security.SecurityException ex)
        {
            throw new UnauthorizedAccessException(
                "Audio Enhancements: chráněné nastavení zařízení (" +
                DescribeEndpoint(path) + ") nelze upravit. Záznam obnovy zůstává zachován.", ex);
        }
    }

    private static void ApplyOwned(IEnumerable<OriginalValue> entries, CancellationToken token)
    {
        ApplyOwnedPhase(entries, token);
    }

    private static void RestoreCore(CancellationToken token)
    {
        if (!File.Exists(JournalPath)) return;
        OriginalValue[] entries = ReadJournal();
        (List<OriginalValue> pending, Exception? firstFailure, bool cancelled) =
            ExecuteRestoreWithPending(entries, token, RestoreOriginalEntry);
        // Remove completed restores from the journal: a subsequent external
        // re-disable is not a write still owned by our old transaction.
        if (pending.Count < entries.Length)
        {
            if (pending.Count == 0) File.Delete(JournalPath);
            else AtomicFileService.WriteText(JournalPath, JsonSerializer.Serialize(pending));
        }
        if (cancelled) token.ThrowIfCancellationRequested();
        if (pending.Count != 0)
            throw new InvalidOperationException(
                $"Audio Enhancements: {pending.Count} zařízení zbývá obnovit " +
                $"(první: {DescribeEndpoint(pending[0].Path)}). " +
                "Záznam pro další pokus obsahuje pouze nedokončená zařízení.", firstFailure);
    }

    private static void RestoreOriginalEntry(OriginalValue entry)
    {
        // An answer from the native core also proves the endpoint key opened, so
        // the disconnected-endpoint rule stays intact; without an answer the
        // reader below still distinguishes a missing key from a missing value.
        RustNativeCore.RegistryValueReading? restoreReading = RustNativeCore.TryReadRegistryValue(
            RegistryHive.LocalMachine, RegistryView.Registry64, entry.Path, Property);
        bool exists;
        bool dword;
        int current;
        if (restoreReading is { } answer)
        {
            exists = answer.Present;
            dword = exists && answer.Kind == (int)RegistryValueKind.DWord;
            current = dword ? Convert.ToInt32(answer.Value) : 0;
        }
        else
        {
            using var read = Registry.LocalMachine.OpenSubKey(entry.Path);
            // A disconnected endpoint must retain its recovery journal record.
            if (read == null)
                throw new InvalidOperationException(
                    "Audio Enhancements: odpojené zařízení; původní nastavení zůstává uloženo.");
            exists = read.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
            dword = exists && read.GetValueKind(Property) == RegistryValueKind.DWord;
            current = dword ? Convert.ToInt32(read.GetValue(Property)) : 0;
        }
        RestoreOriginalEntryPhase(entry, exists, dword, current);
    }

    // Synthetic-friendly collector: failure on one endpoint must not block
    // others. Cancellation retains every not-yet-attempted entry for retry.
    private static (List<T> Pending, Exception? FirstFailure, bool Cancelled)
        ExecuteRestoreWithPending<T>(IReadOnlyList<T> entries,
            CancellationToken token, Action<T> restoreEntry)
    {
        var pending = new List<T>();
        Exception? firstFailure = null;
        for (int i = 0; i < entries.Count; i++)
        {
            if (token.IsCancellationRequested)
            {
                for (; i < entries.Count; i++) pending.Add(entries[i]);
                return (pending, firstFailure, true);
            }
            try { restoreEntry(entries[i]); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Cancellation can occur inside the endpoint operation: retain
                // this endpoint and all entries not yet attempted.
                for (; i < entries.Count; i++) pending.Add(entries[i]);
                return (pending, firstFailure, true);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or
                System.Security.SecurityException or IOException or InvalidOperationException or
                ArgumentException or FormatException or OverflowException or
                System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Vendor property/type/read errors must not erase other
                // endpoints from the durable rollback journal.
                firstFailure ??= ex;
                pending.Add(entries[i]);
            }
        }
        return (pending, firstFailure, false);
    }

    // Testable without opening audio hardware registry keys.
    private static (int Failures, Exception? FirstFailure) ExecuteBestEffortRestore<T>(
        IEnumerable<T> entries, CancellationToken token, Action<T> restoreEntry)
    {
        Exception? firstFailure = null;
        int failures = 0;
        foreach (T entry in entries)
        {
            token.ThrowIfCancellationRequested();
            try { restoreEntry(entry); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or
                System.Security.SecurityException or IOException or InvalidOperationException)
            {
                firstFailure ??= ex;
                failures++;
            }
        }
        return (failures, firstFailure);
    }
}
