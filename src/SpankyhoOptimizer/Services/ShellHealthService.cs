using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record ShellHealthFinding(string Area, string Severity, string Message, bool Repairable);
public sealed record ShellHealthReport(IReadOnlyList<ShellHealthFinding> Findings)
{
    public int Errors => Findings.Count(x => x.Severity.Equals("Error", StringComparison.OrdinalIgnoreCase));
    public int Warnings => Findings.Count(x => x.Severity.Equals("Warning", StringComparison.OrdinalIgnoreCase));
}
public sealed record ShellStartupCost(string Name, double Milliseconds, bool Available);

public static partial class ShellHealthService
{
    private const string BackupKeyPath = @"Software\SpankyhoOptimizer\Backups\ShellHealth";
    private const string CommandProcessorKeyPath = @"Software\Microsoft\Command Processor";
    private static readonly object ProfileAnalysisLock = new();
    private static Task<string?>? _profileAnalysisInFlight;
    private static string? _profileAnalysisFile;
    private static long _profileAnalysisLength;
    private static string? _profileAnalysisHash;
    private static string? _profileAnalysisParserIdentity;
    private static DateTime _profileAnalysisModified;
    private static DateTime _profileAnalysisCachedAt;
    private static bool _profileAnalysisCached;
    private static string? _profileAnalysisError;
    private static int _profileParseStarts;
    private static int _profileExternalStarts;
    private const string ProfileSyntaxPersistentKey = "shell-profile-syntax-v1";
    private static readonly TimeSpan ProfileSyntaxPersistentTtl = TimeSpan.FromHours(6);
    private sealed record ProfileSyntaxDiskSnapshot(
        string ProfilePath, string ContentHash, string ParserIdentity, string? Error);
    internal static int ProfileParseStartsForDiagnostics => Volatile.Read(ref _profileParseStarts);

    private static string GetProfileParserIdentity()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerShell", "7");
        // Both PowerShell parser assembly and fallback host can change syntax behavior.
        static string Stamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}" : path + "|missing";
        }
        return Stamp(Path.Combine(root, "System.Management.Automation.dll")) + ";" +
            Stamp(Path.Combine(root, "pwsh.exe"));
    }

    private static bool ReusableProfileSnapshot(ProfileSyntaxDiskSnapshot? snapshot,
        string path, string hash, string parserIdentity) =>
        snapshot != null &&
        string.Equals(snapshot.ProfilePath, path, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(snapshot.ContentHash, hash, StringComparison.Ordinal) &&
        string.Equals(snapshot.ParserIdentity, parserIdentity, StringComparison.Ordinal);


    public static async Task<ShellHealthReport> AnalyzeAsync(CancellationToken token = default)
    {
        var list = new List<ShellHealthFinding>();
        AnalyzeUserPath(list);
        AnalyzeCmdAutorun(list);
        AnalyzeTerminalJson(list);
        await AnalyzePowerShellProfileAsync(list, token).ConfigureAwait(false);
        return new ShellHealthReport(list);
    }

    public static string RepairRecommended()
    {
        var changed = new List<string>();
        if (RepairUserPath()) changed.Add("User PATH");
        if (RepairTerminalJson()) changed.Add("Windows Terminal JSON");
        return changed.Count == 0
            ? "Nebyla nalezena bezpečně opravitelná odchylka."
            : "Opraveno: " + string.Join(", ", changed) + ".";
    }

    // One pwsh startup instead of six. Each test keeps its own Stopwatch and
    // failure marker; module failures cannot suppress the other five results.
    private static readonly string[] ProfileProbeNames =
        ["PSReadLine", "Terminal-Icons", "PSFzf", "posh-git", "zoxide", "Oh My Posh"];

    private const string BatchedProfileProbeScript = """
$ErrorActionPreference='Stop'
$probes=@(
  { Import-Module PSReadLine -ErrorAction Stop },
  { Import-Module Terminal-Icons -ErrorAction Stop },
  { Import-Module PSFzf -ErrorAction Stop },
  { Import-Module posh-git -ErrorAction Stop },
  { zoxide init powershell | Out-Null },
  { oh-my-posh init pwsh | Out-Null }
)
for($i=0;$i -lt $probes.Count;$i++){
  $sw=[Diagnostics.Stopwatch]::StartNew()
  try {
    & $probes[$i] *>$null
    $sw.Stop()
    'SPANKY_PROFILE_PROBE|'+$i+'|'+$sw.Elapsed.TotalMilliseconds.ToString([Globalization.CultureInfo]::InvariantCulture)
  } catch {
    'SPANKY_PROFILE_PROBE|'+$i+'|NA'
  }
}
""";

    public static async Task<IReadOnlyList<ShellStartupCost>> MeasureKnownProfileCostsAsync(
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string? text = null;
        bool inProcess = false;
        try
        {
            text = await PowerShellCenterService.TryRunScriptInProcessAsync(
                BatchedProfileProbeScript, TimeSpan.FromSeconds(45),
                "Měření PowerShell profilu překročilo časový limit.", token,
                allowErrors: true).ConfigureAwait(false);
            inProcess = text is not null;
        }
        catch (TimeoutException)
        {
            text = string.Empty;
            inProcess = true;
        }

        if (text is null)
        {
            string exe = File.Exists(@"C:\Program Files\PowerShell\7\pwsh.exe")
                ? @"C:\Program Files\PowerShell\7\pwsh.exe" : "pwsh.exe";
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(BatchedProfileProbeScript));
            // Process initialization can briefly run synchronously: keep it off the UI thread.
            var run = await Task.Run(() => ProcessRunner.RunAsync(
                exe, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
                TimeSpan.FromSeconds(45), token), token).ConfigureAwait(false);
            if (run.Success) text = run.StdOut;
        }

        var readings = new double?[ProfileProbeNames.Length];
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (string line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.Trim().Split('|');
                if (fields.Length != 3 || fields[0] != "SPANKY_PROFILE_PROBE" ||
                    !int.TryParse(fields[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int i) || i < 0 || i >= readings.Length) continue;
                if (double.TryParse(fields[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double ms) &&
                    double.IsFinite(ms) && ms >= 0)
                    readings[i] = ms;
            }
        }
        var results = ProfileProbeNames.Select((name, i) =>
            new ShellStartupCost(name, readings[i] ?? 0, readings[i].HasValue)).ToArray();
        LogService.Info("performance", "SHELL_PROFILE_BATCH_PROBE source=" +
            (inProcess ? "inprocess" : "pwsh") + " processStarts=" + (inProcess ? 0 : 1) +
            " probes=" + results.Length + " available=" + results.Count(x => x.Available));
        return results;
    }

    private static void AnalyzeUserPath(List<ShellHealthFinding> list)
    {
        if (RustNativeCore.TryProbeShellUserPath(out int rustDuplicates, out int rustEmpty, out int rustMissing))
        {
            if (rustDuplicates > 0 || rustEmpty > 0)
                list.Add(new ShellHealthFinding(
                    "PATH", "Warning",
                    $"User PATH: duplicity {rustDuplicates}, prázdné položky {rustEmpty}.",
                    true));
            if (rustMissing > 0)
                list.Add(new ShellHealthFinding(
                    "PATH", "Info",
                    $"User PATH obsahuje {rustMissing} aktuálně neexistujících cest; nemažu je automaticky.",
                    false));
            return;
        }
        string raw = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty;
        string[] entries = raw.Split(';', StringSplitOptions.TrimEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int duplicates = 0;
        int empty = 0;
        int missing = 0;

        foreach (string entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry)) { empty++; continue; }
            string normalized = NormalizePathEntry(entry);
            if (!seen.Add(normalized)) duplicates++;
            string expanded = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
            if (!Directory.Exists(expanded)) missing++;
        }

        if (duplicates > 0 || empty > 0)
            list.Add(new ShellHealthFinding(
                "PATH", "Warning",
                $"User PATH: duplicity {duplicates}, prázdné položky {empty}.",
                true));
        if (missing > 0)
            list.Add(new ShellHealthFinding(
                "PATH", "Info",
                $"User PATH obsahuje {missing} aktuálně neexistujících cest; nemažu je automaticky.",
                false));
    }

    private static void AnalyzeTerminalJson(List<ShellHealthFinding> list)
    {
        foreach (string path in TerminalSettingsPaths())
        {
            if (!File.Exists(path)) continue;
            try
            {
                using JsonDocument _ = JsonDocument.Parse(File.ReadAllText(path),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            }
            catch (Exception ex)
            {
                list.Add(new ShellHealthFinding(
                    "Windows Terminal", "Error",
                    $"{Path.GetFileName(path)} není validní JSON: {ex.Message}",
                    true));
            }
        }
    }


    private static bool RepairUserPath()
    {
        string raw = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty;
        string[] entries = raw.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleaned = new List<string>();
        foreach (string entry in entries)
        {
            string normalized = NormalizePathEntry(entry);
            if (seen.Add(normalized)) cleaned.Add(entry.Trim());
        }

        string next = string.Join(';', cleaned);
        if (string.Equals(raw.Trim(';'), next, StringComparison.Ordinal)) return false;

        BackupStringOnce("UserPath", raw);
        Environment.SetEnvironmentVariable("PATH", next, EnvironmentVariableTarget.User);
        return true;
    }


}
