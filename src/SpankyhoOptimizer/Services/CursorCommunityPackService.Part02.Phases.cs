using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class CursorCommunityPackService
{

    internal static string RunCommunityCursorAtomicSmokePhase(string parent, string root, string outside)
    {
        try
        {
            File.WriteAllText(Path.Combine(root, "arrow.cur"), "dummy cursor bytes");
            File.WriteAllText(Path.Combine(root, "pack.ini"),
                "Arrow=arrow.cur" + Environment.NewLine + "Hand=missing.cur");
            bool missingRejected = false;
            try { _ = ResolveValidatedRoles(root); }
            catch (FileNotFoundException) { missingRejected = true; }
            if (!missingRejected)
                throw new InvalidOperationException(
                    "Community pack missing a later cursor role; existing code would partially overwrite registry.");

            File.WriteAllText(Path.Combine(root, "pack.ini"),
                "Arrow=arrow.cur" + Environment.NewLine + "Hand=../outside.cur");
            File.WriteAllText(outside, "dummy");
            bool traversalRejected = false;
            try { _ = ResolveValidatedRoles(root); }
            catch (InvalidDataException) { traversalRejected = true; }
            if (!traversalRejected)
                throw new InvalidOperationException("Community cursor path traversal was accepted.");

            var plan = new[]
            {
                new CursorMutation(false, "Arrow", "new-arrow.cur", RegistryValueKind.String),
                new CursorMutation(true, "Skin", "WindowsDefault", RegistryValueKind.String)
            };
            string Key(CursorMutation change) => (change.Metadata ? "M:" : "C:") + change.Name;

            void VerifyRollback(bool failAfterWrite)
            {
                var originals = new Dictionary<string, CursorSavedValue>(StringComparer.OrdinalIgnoreCase)
                {
                    ["C:Arrow"] = new CursorSavedValue(true, "old-arrow.cur", RegistryValueKind.ExpandString)
                };
                var values = new Dictionary<string, CursorSavedValue>(originals, StringComparer.OrdinalIgnoreCase);
                bool injected = false;
                int rollbackRefreshes = 0;
                bool faulted = false;
                try
                {
                    ApplyCursorMutationBatch(
                        plan,
                        change => values.TryGetValue(Key(change), out var prior)
                            ? prior : new CursorSavedValue(false, null, RegistryValueKind.String),
                        change =>
                        {
                            values[Key(change)] = new CursorSavedValue(true, change.Value, change.Kind);
                            if (failAfterWrite && change.Metadata && !injected)
                            {
                                injected = true;
                                throw new IOException("synthetic post-write registry failure");
                            }
                        },
                        change => { values.Remove(Key(change)); },
                        () =>
                        {
                            if (!failAfterWrite)
                                throw new InvalidOperationException("synthetic scheme confirmation failure");
                        },
                        () => rollbackRefreshes++);
                }
                catch (IOException) when (failAfterWrite) { faulted = true; }
                catch (InvalidOperationException) when (!failAfterWrite) { faulted = true; }

                if (!faulted || rollbackRefreshes != 1 ||
                    values.Count != 1 || !values.TryGetValue("C:Arrow", out var retained) ||
                    (string?)retained.Value != "old-arrow.cur" ||
                    retained.Kind != RegistryValueKind.ExpandString)
                    throw new InvalidOperationException(
                        "Community cursor rollback lost an existing cursor or app metadata.");
            }
            VerifyRollback(failAfterWrite: true);
            VerifyRollback(failAfterWrite: false);

            return "COMMUNITY_CURSOR_ATOMIC_SMOKE_OK missingRoleRejected=true traversalRejected=true " +
                   "postWriteRollback=true refreshFailureRollback=true registryWrites=0";
        }
        finally
        {
            try { Directory.Delete(parent, true); } catch { }
        }
    }
}
