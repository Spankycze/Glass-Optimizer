using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class UpstreamSourceUpdateService
{

    internal static string RunInterruptedSnapshotRecoverySmokePhase(string root)
    {
        try
        {
            string current = Path.Combine(root, "current");
            string previous = Path.Combine(root, "previous");
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current, ".spanky-source-commit"), new string('a', 40));
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "known-good-data");

            // Simulate process death immediately after current -> previous.
            Directory.Move(current, previous);
            RecoverInterruptedSnapshotSwap(root);
            if (!Directory.Exists(current) || Directory.Exists(previous) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data")
                throw new InvalidOperationException(
                    "Interrupted upstream source snapshot swap did not restore known-good current.");

            // Idempotent recovery; a valid current snapshot must never be
            // replaced with an older previous revision.
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, ".spanky-source-commit"), new string('b', 40));
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "older-data");
            RecoverInterruptedSnapshotSwap(root);
            if (File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data" ||
                File.ReadAllText(Path.Combine(previous, "settings.ps1")) != "older-data")
                throw new InvalidOperationException("Recovery overwrote an existing current snapshot.");

            Directory.Delete(current, recursive: true);
            Directory.Delete(previous, recursive: true);
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "unverified-data");
            bool invalidRejected = false;
            try { RecoverInterruptedSnapshotSwap(root); }
            catch (InvalidDataException) { invalidRejected = true; }
            if (!invalidRejected || Directory.Exists(current) || !Directory.Exists(previous))
                throw new InvalidOperationException("Unverified recovery snapshot was promoted or deleted.");

            // A committed swap must reclaim the superseded revision, including a
            // stale 'previous' left behind by an earlier interrupted cycle.
            TryDeleteDirectory(previous);
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current, ".spanky-source-commit"), new string('b', 40));
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "older-committed-data");
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "stale-previous-data");
            string next = Path.Combine(root, "next");
            Directory.CreateDirectory(next);
            File.WriteAllText(Path.Combine(next, ".spanky-source-commit"), new string('c', 40));
            File.WriteAllText(Path.Combine(next, "settings.ps1"), "newer-data");
            CommitSnapshotSwap(root);
            if (Directory.Exists(previous) || Directory.Exists(next) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "newer-data" ||
                File.ReadAllText(Path.Combine(current, ".spanky-source-commit")) != new string('c', 40))
                throw new InvalidOperationException(
                    "Committed upstream snapshot swap kept the superseded revision.");

            // A swap that cannot activate 'next' must leave the old revision
            // exactly where it was instead of reporting a completed update.
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "known-good-data");
            bool swapFailed = false;
            try { CommitSnapshotSwap(root); }
            catch (DirectoryNotFoundException) { swapFailed = true; }
            if (!swapFailed || !Directory.Exists(current) || Directory.Exists(previous) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data")
                throw new InvalidOperationException(
                    "Failed upstream snapshot swap did not restore the previous current state.");

            return "UPSTREAM_SNAPSHOT_RECOVERY_SMOKE_OK restoredCurrent=true " +
                   "existingCurrentPreserved=true invalidPreviousPreserved=true " +
                   "supersededPreviousReclaimed=true failedSwapRestoredCurrent=true networkCalls=0";
        }
        finally { TryDeleteDirectory(root); }
    }
}
