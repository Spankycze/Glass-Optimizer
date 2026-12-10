using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanGuardService
{
    private static bool IsWhitespaceStatusBytes(ReadOnlySpan<byte> bytes)
    {
        foreach (byte ch in bytes)
            if (ch is not (0x20 or 0x09 or 0x0D or 0x0A))
                return false;
        return true;
    }

    private static string DecodeStatusLine(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > GuardStatusLineDisplayLimitBytes)
            bytes = bytes[^GuardStatusLineDisplayLimitBytes..];
        return Encoding.UTF8.GetString(bytes).Trim().TrimStart('\uFEFF');
    }

    internal static async Task<(string? Line, bool Complete)> ReadGuardStatusTailAsync(
        Stream source, CancellationToken token = default, long minimumRecordOffset = 0)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek)
            throw new InvalidOperationException("Power guard status stream musí být čitelný a seekovatelný.");
        ArgumentOutOfRangeException.ThrowIfNegative(minimumRecordOffset);
        token.ThrowIfCancellationRequested();
        long length = source.Length;
        int count = (int)Math.Min(length, GuardStatusTailLimitBytes);
        if (count == 0) return (null, false);
        long start = length - count;
        source.Seek(start, SeekOrigin.Begin);
        byte[] buffer = new byte[count];
        await source.ReadExactlyAsync(buffer.AsMemory(), token).ConfigureAwait(false);
        var result = SelectGuardStatusTailWithOffset(buffer, startsMidLine: start != 0);
        if (minimumRecordOffset > 0 && result.Complete &&
            !IsFreshGuardStatusRecord(start, result.RecordStart, minimumRecordOffset))
            return (result.Line, false);
        return (result.Line, result.Complete);
    }

    internal static bool IsSuccessfulGuardStatusLine(
        string? line, bool complete, string? expectedGuid)
    {
        if (RustNativeCore.TryReadGuardStatusLineIsSuccessful(
                line, expectedGuid, complete, out bool nativeSuccess))
            return nativeSuccess;
        if (!complete || string.IsNullOrWhiteSpace(line) ||
            !Guid.TryParseExact(expectedGuid, "D", out var expected) ||
            expected == Guid.Empty)
            return false;
        var match = GuardSuccessLineRegex.Match(line);
        return match.Success &&
               Guid.TryParseExact(match.Groups["guid"].Value, "D", out var reported) &&
               expected == reported;
    }

    // Safe compiled release policy smoke. Pure byte buffers only; no COM,
    // status file I/O, guard execution or Windows configuration writes.
    internal static bool RunGuardStatus196Smoke()
    {
        const string expected = "11111111-2222-3333-4444-555555555555";
        string ok = "[25.10.2026 04:00:01] OK guid=" + expected +
            " repaired=1 attempt=1";
        string fail = "[25.10.2026 04:00:02] FAIL guid=" + expected +
            " reason=plan-missing";
        var valid = SelectGuardStatusTail(Encoding.UTF8.GetBytes(ok + "\r\n"), false);
        var latestFailure = SelectGuardStatusTail(
            Encoding.UTF8.GetBytes(ok + "\r\n" + fail + "\r\n"), false);
        var incomplete = SelectGuardStatusTail(
            Encoding.UTF8.GetBytes(ok + "\r\n" + fail), false);
        return valid.Complete &&
               IsSuccessfulGuardStatusLine(valid.Line, valid.Complete, expected) &&
               latestFailure.Complete &&
               !IsSuccessfulGuardStatusLine(
                   latestFailure.Line, latestFailure.Complete, expected) &&
               !incomplete.Complete &&
               !IsSuccessfulGuardStatusLine(
                   incomplete.Line, incomplete.Complete, expected) &&
               !IsSuccessfulGuardStatusLine(
                   "note OK guid=" + expected, true, expected) &&
               !IsSuccessfulGuardStatusLine(ok, true,
                   "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    }

    // Pure release smoke for the installed-host admission. It writes nothing and
    // touches no task or privilege: a system binary stands in for a stale host
    // because its FileVersion can never be the version this build emits.
    internal static bool RunGuardHost198Smoke()
    {
        string? host = GuardHostPath();
        if (host is null) return false;
        if (!host.EndsWith("SpankyhoOptimizer.RuntimeHost.exe", StringComparison.OrdinalIgnoreCase) ||
            !host.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                StringComparison.OrdinalIgnoreCase))
            return false;
        // A per-user staged or temporary copy must never be a SYSTEM task target:
        // its owner could replace the binary the guard runs with.
        string staged = RuntimeHostStagePath.GetDirectory(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            RuntimeHostStagePath.CurrentVersion);
        if (HardwareTelemetryBridgeService.IsTrustedSourcePath(staged) ||
            HardwareTelemetryBridgeService.IsTrustedSourcePath(
                Path.Combine(Path.GetTempPath(), "SpankyhoOptimizer.RuntimeHost.exe")) ||
            HardwareTelemetryBridgeService.IsTrustedSourcePath(
                Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles), "OtherVendor",
                    "SpankyhoOptimizer.RuntimeHost.exe")))
            return false;
        if (IsGuardHostVersionCurrent(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), out _))
            return false;
        if (IsGuardHostVersionCurrent(
                Path.Combine(Path.GetTempPath(), "spanky-absent-host-smoke.exe"), out _))
            return false;
        // The path rule must fail closed for a directory and for a missing file
        // instead of treating either as an executable host.
        bool directoryRejected = false, missingRejected = false;
        try { EnsureGuardHostPathSafe(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); }
        catch (InvalidOperationException) { directoryRejected = true; }
        try { EnsureGuardHostPathSafe(Path.Combine(Path.GetTempPath(), "spanky-absent-host-smoke.exe")); }
        catch (InvalidOperationException) { missingRejected = true; }
        return directoryRejected && missingRejected;
    }

    // Compiled, in-memory release smoke: a historical OK is not evidence
    // for a newly requested task Run. No Scheduler/file/registry changes.
    internal static bool RunGuardStatus197Smoke()
    {
        const string guid = "11111111-2222-3333-4444-555555555555";
        string oldOk = "[25.10.2026 04:00:01] OK guid=" + guid +
            " repaired=0 attempt=1\r\n";
        long cursor = Encoding.UTF8.GetByteCount(oldOk);
        var stale = SelectGuardStatusTailWithOffset(
            Encoding.UTF8.GetBytes(oldOk), startsMidLine: false);
        var fresh = SelectGuardStatusTailWithOffset(
            Encoding.UTF8.GetBytes(oldOk + oldOk), startsMidLine: false);
        return stale.Complete &&
               !IsFreshGuardStatusRecord(0, stale.RecordStart, cursor) &&
               fresh.Complete &&
               IsFreshGuardStatusRecord(0, fresh.RecordStart, cursor) &&
               IsSuccessfulGuardStatusLine(fresh.Line, fresh.Complete, guid);
    }

    public static async Task<PowerPlanGuardStatus> ReadStatusAsync(
        string? expectedGuid = null,
        CancellationToken token = default,
        long minimumStatusRecordOffset = 0)
    {
        token.ThrowIfCancellationRequested();

        // Both definitions arrive over one scheduler connection: the status read is
        // what the page and the guard tick repeat, and two handshakes for one pair
        // of names was the whole cost of it.
        string?[] guardXml = await Task.Run(
            () => TaskSchedulerComService.TryGetTaskXmlBatch([TaskName, BootTaskName]), token)
            .ConfigureAwait(false);
        string? logonXml = guardXml[0];
        string? bootXml = guardXml[1];

        string? configuredGuid = TryReadOwnedGuardTaskGuid(logonXml, out string logonGuid)
            ? logonGuid
            : TryReadOwnedGuardTaskGuid(bootXml, out string bootGuid) ? bootGuid : null;

        string normalizedExpected = Guid.TryParse(expectedGuid, out var parsed)
            ? parsed.ToString("D")
            : configuredGuid ?? string.Empty;

        bool logonOk = GuardTaskDefinitionMatches(logonXml, normalizedExpected, boot: false);
        bool bootOk = GuardTaskDefinitionMatches(bootXml, normalizedExpected, boot: true);

        string last = "Guard zatím nemá uložený výsledek.";
        bool completeStatusRecord = false;
        try
        {
            if (File.Exists(GuardStatusPath))
            {
                await using var stream = new FileStream(
                    GuardStatusPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var status = await ReadGuardStatusTailAsync(
                    stream, token, minimumStatusRecordOffset).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(status.Line))
                    last = status.Line;
                completeStatusRecord = status.Complete;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Power plan guard status read failed", ex);
        }

        bool lastOk = IsSuccessfulGuardStatusLine(
            last, completeStatusRecord, normalizedExpected);
        return new PowerPlanGuardStatus(configuredGuid, logonOk, bootOk, last, lastOk);
    }

    internal static bool TaskXmlMatches(string? xml, string guid) =>
        Guid.TryParse(guid, out var expected) &&
        TryReadOwnedGuardTaskGuid(xml, out string actual) &&
        string.Equals(actual, expected.ToString("D"), StringComparison.OrdinalIgnoreCase);


}
