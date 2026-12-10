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
    /// <summary>
    /// Isolated filesystem-only regression. Forces a real file-sharing collision,
    /// then concurrent appends. Never accesses the live repair journal or registry.
    /// Cleans up its own temporary folder in all cases.
    /// </summary>
    public static string RunJournalContentionSmoke()
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "SpankyGuardJournalSmoke-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "isolated.jsonl");
        Directory.CreateDirectory(directory);
        try
        {
            Task blockedWriter;
            using (var existing = new FileStream(path, FileMode.CreateNew, FileAccess.Write,
                FileShare.Read))
            {
                using var starting = new ManualResetEventSlim(false);
                blockedWriter = Task.Run(() =>
                {
                    starting.Set();
                    AppendJournalLine(path, "{\"index\":0}", CancellationToken.None);
                });
                if (!starting.Wait(TimeSpan.FromSeconds(2)))
                    throw new IOException("Journal contention test writer did not start.");
                Thread.Sleep(100); // Force a live read-only-shared writer collision.
            }
            blockedWriter.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();

            // Cancelled PREPARE must not create a journal record, even without
            // a sharing collision; the actual repair checks cancellation
            // immediately after preparing and before touching the registry.
            string cancelledPath = Path.Combine(directory, "cancelled-prepared.jsonl");
            using (var alreadyCancelled = new CancellationTokenSource())
            {
                alreadyCancelled.Cancel();
                bool stopped = false;
                try { AppendJournalLine(cancelledPath, "{\"Phase\":\"Prepared\"}", alreadyCancelled.Token); }
                catch (OperationCanceledException) { stopped = true; }
                if (!stopped || File.Exists(cancelledPath))
                    throw new IOException("Cancelled Prepared journal unexpectedly wrote a record.");
            }

            var parallel = Enumerable.Range(1, 8).Select(i => Task.Run(() =>
                AppendJournalLine(path,
                    JsonSerializer.Serialize(new { index = i }), CancellationToken.None))).ToArray();
            Task.WhenAll(parallel).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            // Cancellation while another process holds the journal must NOT
            // append a late line after the user cancels the operation.
            using (var held = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
            using (var cancelled = new CancellationTokenSource())
            using (var started = new ManualResetEventSlim(false))
            {
                Task attempt = Task.Run(() =>
                {
                    started.Set();
                    AppendJournalLine(path, "{\"index\":999}", cancelled.Token);
                });
                if (!started.Wait(TimeSpan.FromSeconds(2)))
                    throw new IOException("Cancelled journal writer did not start.");
                Thread.Sleep(60);
                cancelled.Cancel();
                bool rejected = false;
                try { attempt.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { rejected = true; }
                if (!rejected)
                    throw new IOException("Cancelled journal write unexpectedly completed.");
            }

            string[] lines = File.ReadAllLines(path);
            if (lines.Length != 9)
                throw new IOException("Journal contention test lost or duplicated entries.");
            var ids = new HashSet<int>();
            foreach (string line in lines)
            {
                using var json = JsonDocument.Parse(line);
                if (!ids.Add(json.RootElement.GetProperty("index").GetInt32()))
                    throw new IOException("Journal contention test produced a duplicate entry.");
            }
            if (ids.Count != 9 || !ids.Contains(0) || !ids.Contains(8))
                throw new IOException("Journal contention test did not preserve all writers.");

            // Regression for independent Guard processes saving different
            // approvals concurrently. Only a disposable test file is used.
            string consentPath = Path.Combine(directory, "isolated-consents.json");
            var consentSaves = AvailableGroups.Select(g => Task.Run(() =>
                WriteApprovalAtomically(consentPath, g.Id, approved: true))).ToArray();
            Task.WhenAll(consentSaves).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            var approvedGroups = ReadApprovals(consentPath);
            if (approvedGroups.Count != AvailableGroups.Length ||
                AvailableGroups.Any(group => !approvedGroups.Contains(group.Id)))
                throw new IOException("Concurrent consent writes lost an approved group.");
            WriteApprovalAtomically(consentPath, "gpu-tdr", approved: false);
            approvedGroups = ReadApprovals(consentPath);
            if (approvedGroups.Count != AvailableGroups.Length - 1 || approvedGroups.Contains("gpu-tdr") ||
                Directory.GetFiles(directory, "isolated-consents.json.*.new").Length != 0)
                throw new IOException("Atomic consent revocation or temporary cleanup failed.");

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
            return "DEFAULT_GUARD_JOURNAL_CONTENTION_OK entries=9 collisions=protected consentWrites=8/8 invalidConsentPreserved=4 liveRegistryWrites=0";
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogService.Info("default-guard", "Temporary journal test cleanup skipped: " +
                    ex.GetType().Name);
            }
        }
    }


}
