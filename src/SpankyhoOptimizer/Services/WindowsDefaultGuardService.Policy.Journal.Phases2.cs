using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    private static void CheckJournalLeaseCases(string directory, string consentPath)
    {
            // An in-flight repair holds the same exclusive lease as the user
            // consent writer. Simulate a journaled repair with a disposable
            // consent file: an independent writer must NOT revoke its approval
            // in between final verification and completion of the operation.
            WriteApprovalAtomically(consentPath, "gpu-tdr", approved: true);
            Task revoke;
            using (var repairLease = AcquireApprovalFileLock(consentPath + ".lock"))
            using (var started = new ManualResetEventSlim(false))
            {
                if (!ReadApprovals(consentPath).Contains("gpu-tdr"))
                    throw new IOException("Repair consent precheck unexpectedly missing.");
                revoke = Task.Run(() =>
                {
                    started.Set();
                    WriteApprovalAtomically(consentPath, "gpu-tdr", approved: false);
                });
                if (!started.Wait(TimeSpan.FromSeconds(2)))
                    throw new IOException("Concurrent approval revoker did not start.");
                Thread.Sleep(80);
                if (revoke.IsCompleted || !ReadApprovals(consentPath).Contains("gpu-tdr"))
                    throw new IOException("Approval was revoked during simulated repair lease.");
            }
            revoke.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
            if (ReadApprovals(consentPath).Contains("gpu-tdr") ||
                ReadApprovals(consentPath).Count != AvailableGroups.Length - 1)
                throw new IOException("Revocation was not applied after repair lease release.");

            // Navigation/cycle cancellation must abort even when an unrelated
            // process is holding the approval file lease. A cancelled Guard
            // must not wait through all twelve contention retries.
            string cancelLockPath = Path.Combine(directory, "cancelled-approval.lock");
            using (var blocker = AcquireApprovalFileLock(cancelLockPath))
            using (var cancellation = new CancellationTokenSource())
            using (var entered = new ManualResetEventSlim(false))
            {
                var waiter = Task.Run(() =>
                {
                    entered.Set();
                    try
                    {
                        using var unexpected = AcquireApprovalFileLock(
                            cancelLockPath, cancellation.Token);
                        throw new IOException("Cancelled Guard unexpectedly acquired consent lease.");
                    }
                    catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                });
                if (!entered.Wait(TimeSpan.FromSeconds(2)))
                    throw new IOException("Guard lock cancellation regression did not start.");
                Thread.Sleep(60);
                cancellation.Cancel();
                waiter.WaitAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();
            }
    }

    private static void CheckJournalSevenApprovalsCases(string directory)
    {
            // New single-switch Registry Guard must save all seven registry
            // approvals atomically without touching the Network/NIC consent.
            string registryTogglePath = Path.Combine(directory, "registry-master.json");
            WriteApprovalAtomically(registryTogglePath, "green-ethernet", approved: true);
            WriteRegistryApprovalsAtomically(registryTogglePath, enabled: true);
            var allEnabled = ReadApprovalsForWrite(registryTogglePath);
            if (allEnabled.Count != AvailableGroups.Length ||
                AvailableGroups.Any(group => !allEnabled.Contains(group.Id)))
                throw new IOException("Registry master failed to atomically enable seven approvals.");
            WriteRegistryApprovalsAtomically(registryTogglePath, enabled: false);
            var allDisabled = ReadApprovalsForWrite(registryTogglePath);
            if (allDisabled.Count != 1 || !allDisabled.Contains("green-ethernet"))
                throw new IOException("Registry master removed NIC consent or left an approved registry.");
            WriteRegistryApprovalsAtomically(registryTogglePath, enabled: false);
            if (Directory.GetFiles(directory, "registry-master.json.*.new").Length != 0)
                throw new IOException("Registry master left temporary files behind.");
            File.WriteAllText(registryTogglePath, "{invalid json");
            bool refusedBulk = false;
            try { WriteRegistryApprovalsAtomically(registryTogglePath, enabled: true); }
            catch (InvalidDataException) { refusedBulk = true; }
            if (!refusedBulk || File.ReadAllText(registryTogglePath) != "{invalid json")
                throw new IOException("Registry master overwrote corrupt existing approvals.");

            // Corrupted JSON, explicit null and a future-version group must be
            // visible to the read-only monitor as unapproved, but never be
            // overwritten by a seemingly fresh/empty consent write.
            string unsafePath = Path.Combine(directory, "unreadable-consents.json");
            foreach (string unsafeContent in new[]
            {
                "{not valid json", "null", "[\"gpu-tdr\",\"future-version-group\"]"
            })
            {
                File.WriteAllText(unsafePath, unsafeContent);
                bool rejected = false;
                try { WriteApprovalAtomically(unsafePath, "service-shutdown", approved: true); }
                catch (InvalidDataException) { rejected = true; }
                if (!rejected || File.ReadAllText(unsafePath) != unsafeContent ||
                    Directory.GetFiles(directory, "unreadable-consents.json.*.new").Length != 0)
                    throw new IOException("Invalid or newer-version consent was overwritten.");
            }
            if (ReadApprovals(unsafePath).Contains("future-version-group"))
                throw new IOException("Read-only consent granted an unknown future group.");
            // Another process can temporarily deny reads of the actual JSON.
            // A failed read must not be mistaken for the first-ever approval.
            const string lockedContent = "[\"gpu-tdr\"]";
            File.WriteAllText(unsafePath, lockedContent);
            using (var unavailable = new FileStream(unsafePath, FileMode.Open,
                FileAccess.ReadWrite, FileShare.None))
            {
                bool refused = false;
                try { WriteApprovalAtomically(unsafePath, "service-shutdown", approved: true); }
                catch (IOException) { refused = true; }
                if (!refused)
                    throw new IOException("Locked existing consent was treated as missing.");
            }
            if (File.ReadAllText(unsafePath) != lockedContent)
                throw new IOException("Temporarily unreadable consent was modified.");
    }
}

