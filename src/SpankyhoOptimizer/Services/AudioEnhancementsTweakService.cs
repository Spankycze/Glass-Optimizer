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

/// <summary>
/// Explicit per-device audio SysFx choice. Saves original endpoint values
/// before writing and only reverses modifications still owned by this app.
/// No change is made merely by opening System Tweaks.
/// </summary>

internal static partial class AudioEnhancementsTweakService
{
    private const string Property = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const string Render = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string Capture = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private static readonly string JournalPath =
        Path.Combine(LogService.Root, "audio-enhancements-ownership.json");

    private sealed record OriginalValue(string Path, bool Existed, int Value);

    internal static Task<bool> IsDisabledAsync(CancellationToken token) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var paths = EnumerateEndpoints(token);
            if (paths.Count == 0) return false;
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                // The native read answers presence, type and value in one query,
                // where the managed reader lists every value name of the endpoint
                // just to prove this one is there.
                RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                    RegistryHive.LocalMachine, RegistryView.Registry64, path, Property);
                if (reading is { } answer)
                {
                    if (!answer.Present || answer.Kind != (int)RegistryValueKind.DWord ||
                        Convert.ToInt32(answer.Value) != 1)
                        return false;
                    continue;
                }
                using var key = Registry.LocalMachine.OpenSubKey(path);
                if (key == null ||
                    !key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase) ||
                    key.GetValueKind(Property) != RegistryValueKind.DWord ||
                    Convert.ToInt32(key.GetValue(Property)) != 1)
                    return false;
            }
            return true;
        }, token);

    internal static Task SetDisabledAsync(bool disabled, CancellationToken token) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            // The setting is machine-wide. Serialize explicit writes across
            // elevated worker processes without starting a polling thread.
            using var mutex = new Mutex(false, @"Global\SpankyhoOptimizerAudioFxTransaction");
            bool acquired = false;
            try
            {
                acquired = WaitForAudioMutex(mutex, token, TimeSpan.FromSeconds(15));
                if (!acquired) throw new TimeoutException("Audio Enhancements: jiná změna stále probíhá.");
                token.ThrowIfCancellationRequested();
                if (disabled) DisableCore(token);
                else RestoreCore(token);
            }
            finally { if (acquired) mutex.ReleaseMutex(); }
        }, token);

    // WaitAny keeps cancellation responsive while preserving OS-thread mutex
    // ownership: caller must ReleaseMutex from the same worker thread.
    // Do not check cancellation after successful acquisition here: only the
    // caller knows it now owns the mutex and can release it in its finally.
    private static bool WaitForAudioMutex(Mutex mutex, CancellationToken token,
        TimeSpan timeout)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            int signaled = WaitHandle.WaitAny(
                new WaitHandle[] { mutex, token.WaitHandle }, timeout);
            if (signaled == 0) return true;
            if (signaled == 1) token.ThrowIfCancellationRequested();
            return false;
        }
        catch (AbandonedMutexException ex) when (ex.MutexIndex == 0)
        {
            // WaitAny acquired the abandoned mutex on the current thread.
            return true;
        }
    }

    private static List<string> EnumerateEndpoints(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        IReadOnlyList<RustNativeCore.AudioEndpointId>? native = RustNativeCore.TryReadAudioEndpoints(token);
        if (native is not null)
        {
            var nativeEndpoints = new List<string>(native.Count);
            foreach (RustNativeCore.AudioEndpointId endpoint in native)
            {
                token.ThrowIfCancellationRequested();
                string path = (endpoint.IsOutput ? Render : Capture) + @"\" + endpoint.Id +
                              @"\FxProperties";
                if (AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(path))
                    nativeEndpoints.Add(path);
            }
            return nativeEndpoints;
        }

        var endpoints = new List<string>();
        foreach (string rootPath in new[] { Render, Capture })
        {
            token.ThrowIfCancellationRequested();
            using var root = Registry.LocalMachine.OpenSubKey(rootPath);
            if (root == null) continue;
            foreach (string id in root.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                string endpoint = rootPath + @"\" + id + @"\FxProperties";
                if (!AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(endpoint))
                    continue;
                // Otevře se z už drženého audio rootu: jeden segment cesty na endpoint
                // místo opakovaného procházení HKLM pro každý z nich.
                using var properties = root.OpenSubKey(id + @"\FxProperties");
                if (properties != null) endpoints.Add(endpoint);
            }
        }
        return endpoints;
    }

    private static void DisableCore(CancellationToken token)
    {
        if (File.Exists(JournalPath))
        {
            // Never replace an outstanding rollback journal with a new baseline.
            OriginalValue[] pending = ReadJournal();
            if (pending.Length == 0)
                throw new InvalidOperationException("Chybí platný záznam pro obnovení Audio Enhancements.");

            // Audio endpoints may have been connected since the initial ON.
            // Extend the saved originals durably BEFORE changing any new
            // endpoint; never silently report success while leaving it enabled.
            var recorded = new HashSet<string>(
                pending.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            var added = new List<OriginalValue>();
            foreach (string path in EnumerateEndpoints(token))
            {
                token.ThrowIfCancellationRequested();
                if (recorded.Contains(path)) continue;
                bool exists;
                int original;
                RustNativeCore.RegistryValueReading? snapshotReading = RustNativeCore.TryReadRegistryValue(
                    RegistryHive.LocalMachine, RegistryView.Registry64, path, Property);
                if (snapshotReading is { } answer)
                {
                    exists = answer.Present;
                    if (exists && answer.Kind != (int)RegistryValueKind.DWord)
                        throw new InvalidOperationException("Nové zvukové zařízení používá nepodporovaný typ efektů.");
                    original = exists ? Convert.ToInt32(answer.Value) : 0;
                }
                else
                {
                    using var key = Registry.LocalMachine.OpenSubKey(path);
                    if (key == null) continue;
                    exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
                    if (exists && key.GetValueKind(Property) != RegistryValueKind.DWord)
                        throw new InvalidOperationException("Nové zvukové zařízení používá nepodporovaný typ efektů.");
                    original = exists ? Convert.ToInt32(key.GetValue(Property)) : 0;
                }
                if (!AudioEnhancementsOwnershipPolicy.NeedsNewEndpointSnapshot(
                        false, exists, original)) continue;
                added.Add(new OriginalValue(path, exists, original));
            }

            HashSet<string>? freshlyCapturedPaths = added.Count == 0 ? null :
                new HashSet<string>(added.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            if (added.Count != 0)
            {
                if (pending.Length + added.Count > 1024)
                    throw new InvalidOperationException("Audio Enhancements: příliš mnoho zvukových zařízení.");
                var expanded = new OriginalValue[pending.Length + added.Count];
                Array.Copy(pending, expanded, pending.Length);
                added.CopyTo(expanded, pending.Length);
                // Refuse inaccessible endpoint writes before enlarging the
                // recovery journal. Do not touch the live audio registry.
                PreflightWriteAccess(expanded, token, freshlyCapturedPaths);
                // Reuses the project's atomic, flush-to-disk replace path.
                AtomicFileService.WriteText(JournalPath, JsonSerializer.Serialize(expanded));
                pending = expanded;
            }
            if (added.Count == 0) PreflightWriteAccess(pending, token);
            ApplyOwned(pending, token);
            return;
        }

        var originals = new List<OriginalValue>();
        foreach (string path in EnumerateEndpoints(token))
        {
            token.ThrowIfCancellationRequested();
            RustNativeCore.RegistryValueReading? captureReading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.LocalMachine, RegistryView.Registry64, path, Property);
            bool exists;
            int original;
            if (captureReading is { } answer)
            {
                exists = answer.Present;
                if (exists && answer.Kind != (int)RegistryValueKind.DWord)
                    throw new InvalidOperationException("Audio endpoint používá jiný typ FxProperties.");
                original = exists ? Convert.ToInt32(answer.Value) : 0;
            }
            else
            {
                using var key = Registry.LocalMachine.OpenSubKey(path);
                if (key == null) continue;
                exists = key.GetValueNames().Contains(Property, StringComparer.OrdinalIgnoreCase);
                if (exists && key.GetValueKind(Property) != RegistryValueKind.DWord)
                    throw new InvalidOperationException("Audio endpoint používá jiný typ FxProperties.");
                original = exists ? Convert.ToInt32(key.GetValue(Property)) : 0;
            }
            if (exists && original == 1) continue; // Already disabled outside this app.
            originals.Add(new OriginalValue(path, exists, original));
        }
        if (originals.Count == 0) return;

        // Fail before journaling/mutating when Windows denies access to
        // an endpoint. This prevents a spurious rollback of untouched keys.
        var firstCapturedPaths = new HashSet<string>(
            originals.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        PreflightWriteAccess(originals, token, firstCapturedPaths);
        // Write-ahead journal ensures recovery after an interrupted write.
        WriteJournal(originals);
        try { ApplyOwned(originals, token); }
        catch
        {
            try { RestoreCore(CancellationToken.None); }
            catch { /* Preserve the journal for a later manual retry. */ }
            throw;
        }
    }

    // Give a precise, read-only endpoint identifier on ACL errors, without
    // modifying Windows/vendor permissions or disclosing unrelated registry paths.
    private static string DescribeEndpoint(string path)
    {
        if (!AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(path))
            return "neznámé zvukové zařízení";
        bool output = path.StartsWith(Render + @"\", StringComparison.OrdinalIgnoreCase);
        int end = path.LastIndexOf('\\');
        int start = path.LastIndexOf('\\', end - 1) + 1;
        return (output ? "výstup " : "vstup ") + path[start..end];
    }


}
