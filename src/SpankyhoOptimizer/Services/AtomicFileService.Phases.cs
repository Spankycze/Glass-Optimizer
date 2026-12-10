using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AtomicFileService
{

    internal static async Task<string> RunAtomicReplacementSmokeAsyncPhase(string directory, string target, string legacyBackup)
    {
        try
        {
            File.WriteAllText(target, "OLD");
            // An unrelated legacy backup is not a disposable scratch file.
            File.WriteAllText(legacyBackup, "KEEP-LEGACY-BACKUP");

            await WriteTextAsync(target, "ASYNC").ConfigureAwait(false);
            if (File.ReadAllText(target) != "ASYNC" ||
                File.ReadAllText(legacyBackup) != "KEEP-LEGACY-BACKUP")
                throw new InvalidOperationException("Atomic async replacement clobbered a preexisting backup.");

            WriteText(target, "SYNC");
            if (File.ReadAllText(target) != "SYNC" ||
                File.ReadAllText(legacyBackup) != "KEEP-LEGACY-BACKUP")
                throw new InvalidOperationException("Atomic sync replacement clobbered a preexisting backup.");

            // A crashed writer's stale sidecar must be reclaimed; a live
            // writer's fresh sidecar in another process must survive.
            string staleTemp = target + ".tmp." + new string('a', 32);
            string liveTemp = target + ".tmp." + new string('b', 32);
            File.WriteAllText(staleTemp, "stale");
            File.SetLastWriteTimeUtc(staleTemp, DateTime.UtcNow.AddMinutes(-30));
            File.WriteAllText(liveTemp, "live");
            WriteText(target, "STALE-CLEANUP");
            if (File.Exists(staleTemp) || !File.Exists(liveTemp))
                throw new InvalidOperationException(
                    "Atomic stale-temp cleanup kept a crashed sidecar or removed a live writer's temp.");
            File.Delete(liveTemp);

            // Pre-serialized byte payloads must use the same safe replacement.
            byte[] payload = Encoding.UTF8.GetBytes("{\"payload\":\"BYTES\"}");
            WriteAllBytesAtomic(target, payload);
            if (!File.ReadAllBytes(target).SequenceEqual(payload) ||
                Directory.GetFiles(directory, "health-fixture.json.tmp.*").Length != 0)
                throw new InvalidOperationException(
                    "Atomic byte replacement lost its payload or left a sidecar behind.");

            // Callers that keep their own swap rule stage through the durable
            // writers: CREATE_NEW must refuse a pre-existing path and the bytes
            // that survive must be exactly what the rename will publish.
            string stagedText = Path.Combine(directory, "staged-text");
            WriteDurableTemp(stagedText, "STAGED");
            bool createNewRefused;
            try { WriteDurableTemp(stagedText, "SECOND"); createNewRefused = false; }
            catch (IOException) { createNewRefused = true; }
            string stagedAsync = Path.Combine(directory, "staged-async");
            await WriteDurableTempAsync(stagedAsync, "{\"stage\":1}").ConfigureAwait(false);
            if (!createNewRefused || File.ReadAllText(stagedText) != "STAGED" ||
                File.ReadAllText(stagedAsync) != "{\"stage\":1}")
                throw new InvalidOperationException(
                    "Durable staging reused an existing sidecar or altered its payload.");

            // Several independent callers (GUI + RuntimeHost) may publish the
            // same status file. Each must own its temp file without ever
            // renaming, deleting or overwriting another caller's sidecar.
            var tasks = new Task[8];
            for (int i = 0; i < tasks.Length; i++)
            {
                int index = i;
                tasks[i] = Task.Run(() => WriteText(target, "WRITER-" + index));
            }
            await Task.WhenAll(tasks).ConfigureAwait(false);
            string final = File.ReadAllText(target);
            if (!final.StartsWith("WRITER-", StringComparison.Ordinal) ||
                !int.TryParse(final.AsSpan("WRITER-".Length), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int indexOfWriter) ||
                indexOfWriter is < 0 or >= 8 ||
                File.ReadAllText(legacyBackup) != "KEEP-LEGACY-BACKUP" ||
                Directory.GetFiles(directory, "health-fixture.json.tmp.*").Length != 0)
                throw new InvalidOperationException("Atomic concurrent writes lost a complete result or damaged a sidecar.");
            return "ATOMIC_REPLACEMENT_SMOKE_OK sync=true async=true legacyBackupPreserved=true " +
                "concurrentWriters=8 staleTempReclaimed=true liveTempPreserved=true bytesAtomic=true " +
                "durableStaging=true stagingCreateNewGuard=true";
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }
}
