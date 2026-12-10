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

    private static void CheckJournalCollisionCases(string path, string directory)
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
    }

    private static string CheckJournalConcurrentApprovalCases(string directory)
    {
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
        return consentPath;
    }
}

