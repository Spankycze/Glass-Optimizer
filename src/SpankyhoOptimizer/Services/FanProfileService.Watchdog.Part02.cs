using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{
    // Synthetic file input only; no live heartbeat, HID access, fan changes,
    // watchdog activation or user process termination.
    internal static string RunFanHeartbeatInputSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-heartbeat-input-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "heartbeat.txt");
            string valid = $"12345|{new DateTime(2026, 10, 26, 21, 0, 0, DateTimeKind.Utc):O}";
            File.WriteAllText(file, valid);
            DateTime fixtureUtc = new(2026, 10, 26, 21, 0, 0, DateTimeKind.Utc);
            if (!TryReadHeartbeatPid(file, out int pid, out DateTime reportedUtc) ||
                pid != 12345 || reportedUtc != fixtureUtc ||
                !IsHeartbeatEvidenceFresh(fixtureUtc.AddSeconds(1), reportedUtc,
                    fixtureUtc.AddSeconds(10), TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("Valid fan heartbeat rejected.");
            // An unrelated metadata touch must not make a stale heartbeat
            // appear live, and an embedded future timestamp is not trustworthy.
            if (IsHeartbeatEvidenceFresh(fixtureUtc.AddSeconds(1),
                    fixtureUtc.AddMinutes(-5), fixtureUtc.AddSeconds(10),
                    TimeSpan.FromSeconds(30)) ||
                IsHeartbeatEvidenceFresh(fixtureUtc.AddSeconds(1),
                    fixtureUtc.AddMinutes(2), fixtureUtc.AddSeconds(10),
                    TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("Stale or future fan heartbeat was trusted.");
            int rejected = 0;
            foreach (string invalid in new[]
            {
                "12345",
                "0|2026-10-26T21:00:00.0000000Z",
                "-1|2026-10-26T21:00:00.0000000Z",
                "not-a-pid|2026-10-26T21:00:00.0000000Z",
                "12345|not-a-date",
                valid + "|injected",
                valid + "\n",
                new string('7', MaxHeartbeatBytes + 1)
            })
            {
                File.WriteAllText(file, invalid);
                if (TryReadHeartbeatPid(file, out _, out _))
                    throw new InvalidOperationException(
                        "Malformed/unbounded fan heartbeat was trusted.");
                rejected++;
            }
            File.WriteAllBytes(file, new byte[] { 0xFF, 0xFE, 0x00 });
            if (TryReadHeartbeatPid(file, out _, out _))
                throw new InvalidOperationException("Non-ASCII fan heartbeat was trusted.");
            rejected++;
            // The same atomic writer used by the live agent must remain
            // readable without transient in-place partial payloads.
            AtomicFileService.WriteText(file, valid);
            if (!TryReadHeartbeatPid(file, out pid, out reportedUtc) || pid != 12345 ||
                reportedUtc != fixtureUtc)
                throw new InvalidOperationException("Atomic fan heartbeat was rejected.");
            // Reproduce the failure case with an actual isolated file: a
            // recently touched filesystem entry carrying an old agent time.
            File.WriteAllText(file, $"12345|{fixtureUtc.AddMinutes(-5):O}");
            File.SetLastWriteTimeUtc(file, fixtureUtc.AddSeconds(10));
            if (!TryReadHeartbeatPid(file, out pid, out reportedUtc) ||
                pid != 12345 ||
                IsHeartbeatEvidenceFresh(File.GetLastWriteTimeUtc(file), reportedUtc,
                    fixtureUtc.AddSeconds(11), TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("Touched stale fan heartbeat was trusted.");

            // Exercise BOTH fan-agent version readers' shared bounded
            // admission using isolated files, never the running agent.
            string versionFile = Path.Combine(root, "fan-agent-version.txt");
            if (!TryReadAgentVersion(versionFile, out string absent) ||
                absent.Length != 0)
                throw new InvalidOperationException("Missing agent version was not first-run safe.");
            File.WriteAllText(versionFile, "16.286.0");
            if (!TryReadAgentVersion(versionFile, out string accepted) ||
                accepted != "16.286.0" ||
                !FanAgentVersionPolicy.ShouldRequestUpdate("16.287.0", accepted) ||
                FanAgentVersionPolicy.ShouldRequestUpdate(accepted, accepted))
                throw new InvalidOperationException("Valid fan-agent version policy regressed.");
            int rejectedVersions = 0;
            foreach (string invalidVersion in new[]
            {
                "", "not-a-version", "16.286.0|restart",
                "16.286.0\n", "016.286.0", "16.286.-1",
                new string('9', MaxAgentVersionBytes + 1)
            })
            {
                File.WriteAllText(versionFile, invalidVersion);
                if (TryReadAgentVersion(versionFile, out _))
                    throw new InvalidOperationException("Malformed fan-agent version was trusted.");
                rejectedVersions++;
            }
            File.WriteAllBytes(versionFile, new byte[] { 0xFF, 0xFE, 0x00 });
            if (TryReadAgentVersion(versionFile, out _))
                throw new InvalidOperationException("Invalid UTF-8 fan-agent version was trusted.");
            rejectedVersions++;
            AtomicFileService.WriteText(versionFile, "16.286.0");
            if (!TryReadAgentVersion(versionFile, out accepted) ||
                accepted != "16.286.0")
                throw new InvalidOperationException("Atomic fan-agent version was rejected.");
            return $"FAN_HEARTBEAT_BOUNDED_INPUT_SMOKE_OK rejected={rejected} maxBytes={MaxHeartbeatBytes} " +
                   $"agentVersionRejected={rejectedVersions} agentVersionMaxBytes={MaxAgentVersionBytes} " +
                   "validUtc=true atomic=true fanWrites=0 realHeartbeatUntouched=true";
        }
        finally { try { Directory.Delete(root, recursive: true); } catch { } }
    }


}
