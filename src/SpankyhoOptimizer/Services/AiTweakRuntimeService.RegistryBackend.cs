using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    private sealed class RegistryBackend : IAiTweakRuntimeBackend
    {
        private readonly TweakEngine _engine = new();
        private static readonly bool IsElevated = ReadElevation();
        private static bool ReadElevation()
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        public string DeferredReason(TweakDefinition t) =>
            t.RequiresAdmin && t.RegistryHive != RegistryHive.CurrentUser && !IsElevated
                ? "Requires administrator; waits for elevated runtime" : string.Empty;
        private void CheckAdmin(TweakDefinition t)
        {
            string reason = DeferredReason(t);
            if (reason.Length != 0) throw new UnauthorizedAccessException(reason);
        }
        public Task<string> CaptureAsync(TweakDefinition t, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CheckAdmin(t);
            // The native point read answers existence, type and value in one
            // query. The managed reader below enumerates every value name of the
            // key merely to prove this one name exists.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                t.RegistryHive!.Value, RegistryView.Registry64, t.RegistryPath!, t.RegistryValueName!);
            if (reading is { } answer)
            {
                if (!answer.Present) return Task.FromResult("missing");
                if (answer.Kind != (int)RegistryValueKind.DWord)
                    throw new InvalidOperationException("Non-DWORD original: manual review");
                return Task.FromResult("DWord:" + Convert.ToInt32(answer.Value)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            using var root = RegistryKey.OpenBaseKey(t.RegistryHive!.Value, RegistryView.Registry64);
            using var key = root.OpenSubKey(t.RegistryPath!);
            if (key == null || !key.GetValueNames().Contains(t.RegistryValueName!, StringComparer.OrdinalIgnoreCase))
                return Task.FromResult("missing");
            if (key.GetValueKind(t.RegistryValueName!) != RegistryValueKind.DWord)
                throw new InvalidOperationException("Non-DWORD original: manual review");
            return Task.FromResult("DWord:" + Convert.ToInt32(key.GetValue(t.RegistryValueName!)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        public Task<bool> IsEnabledAsync(TweakDefinition t, CancellationToken token) => t.DetectAsync(token);
        public string ExpectedSignature(TweakDefinition t) => "DWord:" + t.RegistryEnabledValue!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        private static TweakDefinition Owned(TweakDefinition t, string id) => TweakFactory.Dword(
            id, t.Section, t.Group, t.Name, t.Description, t.RegistryHive!.Value, t.RegistryPath!, t.RegistryValueName!,
            (int)t.RegistryEnabledValue!.Value, recommended: true, minWindowsBuild: t.MinWindowsBuild, requiresAdmin: t.RequiresAdmin && t.RegistryHive != RegistryHive.CurrentUser);
        public async Task ApplyAsync(TweakDefinition t, string backupId, CancellationToken token)
        {
            var owned = Owned(t, backupId);
            await _engine.DetectAsync(new[] { owned }, token).ConfigureAwait(false);
            if (!owned.IsLoaded) throw new InvalidOperationException("AI compatibility/detection failed: " + t.Id);
            owned.Pending = true;
            var errors = await _engine.ApplyAsync(new[] { owned }, token).ConfigureAwait(false);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("; ", errors));
        }
        public async Task RestoreAsync(TweakDefinition t, string backupId, string original, CancellationToken token)
        {
            var errors = await _engine.RestoreOriginalAsync(new[] { Owned(t, backupId) }, token).ConfigureAwait(false);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("; ", errors));
        }
    }
}

