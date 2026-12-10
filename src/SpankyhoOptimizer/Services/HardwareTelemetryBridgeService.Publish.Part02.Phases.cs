using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{

    private static (string Folder, string Source, string Destination) RunBridgeAtomicFixturePhase()
    {
        string folder = Path.Combine(Path.GetTempPath(),
            "SpankyBridgeAtomicSmoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string source = Path.Combine(folder, "snapshot.tmp");
        string destination = Path.Combine(folder, "snapshot.json");
            // Exercise the production UTF-8 serialization contract in an isolated
            // temp directory; never touch the active SYSTEM bridge snapshot.
            var fixture = new HardwareTelemetryBridgeSnapshot(
                new DateTime(2026, 10, 18, 6, 0, 0, DateTimeKind.Utc),
                15572, "15.4.1474", true, 51.2, "CPU Package",
                "AMD Ryzen 7 3700X", 12.3, 4249, 63.2, 1, 39.8, "Motherboard");
            // Run the production mapper against both valid and intentionally
            // non-finite synthetic sensors. Nothing touches the live bridge.
            var cleanSample = new CpuTemperatureService.CpuTelemetrySample(
                51.2, "CPU Package", "AMD Ryzen 7 3700X", 12.3, 4249, 63.2,
                39.8, "Motherboard");
            var cleanMapped = BuildSnapshot(cleanSample, "15.4.1474", true);
            if (cleanMapped.CpuTempC != fixture.CpuTempC ||
                cleanMapped.CpuLoadPercent != fixture.CpuLoadPercent ||
                cleanMapped.PackagePowerW != fixture.PackagePowerW ||
                cleanMapped.MotherboardTempC != fixture.MotherboardTempC)
                throw new InvalidOperationException("Finite bridge telemetry changed during sanitization.");
            var invalidSample = cleanSample with
            {
                Celsius = double.NaN,
                LoadPercent = double.PositiveInfinity,
                EffectiveClockMHz = double.NegativeInfinity,
                PackagePowerW = double.NaN,
                MotherboardTempC = double.PositiveInfinity
            };
            var safe = BuildSnapshot(invalidSample, "15.4.1474", true);
            if (safe.CpuTempC != null || safe.CpuLoadPercent != null ||
                safe.EffectiveClockMHz != null || safe.PackagePowerW != null ||
                safe.MotherboardTempC != null ||
                JsonSerializer.Deserialize<HardwareTelemetryBridgeSnapshot>(
                    JsonSerializer.SerializeToUtf8Bytes(safe)) != safe)
                throw new InvalidOperationException("Non-finite bridge telemetry was not safely represented as null.");
            byte[] expectedUtf8 = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(fixture));
            File.WriteAllBytes(source, JsonSerializer.SerializeToUtf8Bytes(fixture));
            if (!File.ReadAllBytes(source).AsSpan().SequenceEqual(expectedUtf8))
                throw new InvalidOperationException("Hardware bridge UTF-8 JSON differs from legacy output.");
            var roundTrip = JsonSerializer.Deserialize<HardwareTelemetryBridgeSnapshot>(File.ReadAllBytes(source));
            if (roundTrip != fixture)
                throw new InvalidOperationException("Hardware bridge UTF-8 JSON failed round-trip.");
        return (folder, source, destination);
    }

    private static string RunBridgeAtomicRetryPhase(string source, string destination)
    {
            File.WriteAllText(destination, "last-good");
            File.WriteAllText(source, "new-snapshot");
            int moves = 0;
            int waitMs = 0;
            int attempt = MoveSnapshotWithRetry(source, destination,
                (from, to, overwrite) =>
                {
                    moves++;
                    if (moves == 1) throw new UnauthorizedAccessException("injected transient denial");
                    if (moves == 2) throw new IOException("injected transient share violation");
                    File.Move(from, to, overwrite);
                }, ms => waitMs += ms);
            if (attempt != 3 || moves != 3 || waitMs != 120 ||
                File.ReadAllText(destination) != "new-snapshot" || File.Exists(source))
                throw new InvalidOperationException("Atomic snapshot retries failed to recover.");

            File.WriteAllText(source, "not-committed");
            int persistentMoves = 0;
            bool persistentErrorObserved = false;
            try
            {
                MoveSnapshotWithRetry(source, destination,
                    (_, _, _) =>
                    {
                        persistentMoves++;
                        throw new UnauthorizedAccessException("injected persistent denial");
                    }, _ => { });
            }
            catch (UnauthorizedAccessException) { persistentErrorObserved = true; }

            if (!persistentErrorObserved || persistentMoves != SnapshotRenameAttempts ||
                File.ReadAllText(destination) != "new-snapshot" ||
                File.ReadAllText(source) != "not-committed")
                throw new InvalidOperationException("Failed atomic snapshot move corrupted last-good data.");

            File.WriteAllText(source, "subsequent-recovered-snapshot");
            int recovery = MoveSnapshotWithRetry(source, destination,
                File.Move, _ => { });
            if (recovery != 1 ||
                File.ReadAllText(destination) != "subsequent-recovered-snapshot" ||
                File.Exists(source))
                throw new InvalidOperationException("A later healthy tick did not recover snapshot replacement.");

            return "HARDWARE_BRIDGE_ATOMIC_RENAME_RECOVERY_SMOKE_OK " +
                "transientDenial=2 attempts=3 backoffMs=120 " +
                "persistentFailureRetainsLastGood=true subsequentRecovery=true protectedWrites=0 utf8RoundTrip=true";
    }
}

