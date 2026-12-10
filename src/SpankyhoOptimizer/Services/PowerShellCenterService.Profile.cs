using System.Text;
using System.IO;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private const string MarkerStart = "# >>> Spankyho Optimizer PowerShell Center >>>";

    private const string MarkerEnd = "# <<< Spankyho Optimizer PowerShell Center <<<";

    public static void ApplyPsReadLineProfile(PsReadLineProfileOptions options)
    {
        string profile = PowerShell7ProfilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
        string existing = File.Exists(profile) ? File.ReadAllText(profile) : string.Empty;
        string cleaned = RemoveManagedBlock(existing);

        string predictionSource = options.PredictionSource switch
        {
            "None" => "None",
            "HistoryAndPlugin" => "HistoryAndPlugin",
            "Plugin" => "Plugin",
            _ => "History"
        };
        string predictionView = string.Equals(options.PredictionViewStyle, "InlineView", StringComparison.OrdinalIgnoreCase)
            ? "InlineView"
            : "ListView";
        string editMode = options.EditMode is "Emacs" or "Vi" ? options.EditMode : "Windows";

        var sb = new StringBuilder();
        sb.AppendLine(MarkerStart);
        sb.AppendLine("Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {");
        ApplyPsReadLineProfilePhase(options, profile, cleaned, predictionSource, predictionView, editMode, sb);
    }

    public static void RemovePsReadLineProfileBlock()
    {
        string profile = PowerShell7ProfilePath;
        if (!File.Exists(profile)) return;
        File.WriteAllText(profile, RemoveManagedBlock(File.ReadAllText(profile)).TrimEnd() + Environment.NewLine,
            new UTF8Encoding(false));
    }

    private static string RemoveManagedBlock(string text)
    {
        int start = text.IndexOf(MarkerStart, StringComparison.Ordinal);
        if (start < 0) return text;
        int end = text.IndexOf(MarkerEnd, start, StringComparison.Ordinal);
        if (end < 0) return text[..start];
        end += MarkerEnd.Length;
        while (end < text.Length && (text[end] == '\r' || text[end] == '\n')) end++;
        return text.Remove(start, end - start);
    }

    public static void RemoveManagedProfileTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return;
        string profile = PowerShell7ProfilePath;
        if (!File.Exists(profile)) return;

        string text = File.ReadAllText(profile);
        string marker = "# Spankyho:" + tag.Trim();
        int start = text.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return;

        int firstEnd = text.IndexOf('\n', start);
        if (firstEnd < 0) firstEnd = text.Length;
        int secondEnd = firstEnd < text.Length ? text.IndexOf('\n', firstEnd + 1) : -1;
        int end = secondEnd < 0 ? text.Length : secondEnd + 1;
        File.WriteAllText(profile, text.Remove(start, end - start).TrimEnd() + Environment.NewLine,
            new UTF8Encoding(false));
    }
    public static void EnableZoxideInProfile()
    {
        const string command = "$cache=Join-Path $env:LOCALAPPDATA 'SpankyhoOptimizer\\Cache\\zoxide-init.ps1'; if(Test-Path -LiteralPath $cache){. $cache}else{$z=Get-Command zoxide -ErrorAction SilentlyContinue;if($z){New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cache)|Out-Null;& $z.Source init powershell | Set-Content -LiteralPath $cache -Encoding utf8;. $cache}}";
        EnsureProfileLine(DeferredProfileLine(command), "zoxide");
    }

    public static void EnableOhMyPoshInProfile(string themePath = "")
    {
        string command = RustNativeCore.TryBuildOhMyPoshCommand(themePath, out string nativeCommand)
            ? nativeCommand
            : (string.IsNullOrWhiteSpace(themePath)
                ? "oh-my-posh init pwsh | Invoke-Expression"
                : $"oh-my-posh init pwsh --config '{themePath.Replace("'", "''")}' | Invoke-Expression");
        EnsureProfileLine(DeferredProfileLine(command), "OhMyPosh");
    }

    private static string DeferredProfileLine(string command)
    {
        if (RustNativeCore.TryBuildDeferredPowerShellProfileLine(command, out string nativeLine))
            return nativeLine;
        string escaped = command.Replace("'", "''", StringComparison.Ordinal);
        return $"Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {{ Invoke-Expression '{escaped}' }} | Out-Null";
    }

    private static void EnsureProfileLine(string line, string tag)
    {
        string profile = PowerShell7ProfilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
        string existing = File.Exists(profile) ? File.ReadAllText(profile) : string.Empty;
        if (RustNativeCore.TryUpsertPowerShellProfileLine(existing, tag, line, out bool changed, out string nativeUpdated))
        {
            if (changed)
                File.WriteAllText(profile, nativeUpdated, new UTF8Encoding(false));
            return;
        }
        string marker = $"# Spankyho:{tag}";

        int markerIndex = existing.IndexOf(marker, StringComparison.Ordinal);
        EnsureProfileLinePhase(line, profile, existing, marker, markerIndex);
    }

    public static int ApplyFastStartupProfile()
    {
        string profile = PowerShell7ProfilePath;
        if (!File.Exists(profile)) return 0;

        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) File.Copy(profile, backup, false);

        string text = File.ReadAllText(profile);
        if (RustNativeCore.TryStripFastStartupPowerShellProfile(text, out int nativeRemoved, out string nativeUpdated))
        {
            if (nativeRemoved > 0)
                File.WriteAllText(profile, nativeUpdated, new UTF8Encoding(false));
            return nativeRemoved;
        }
        int removed = 0;
        return ApplyFastStartupProfilePhase(profile, text, removed);
    }

    public static bool RestoreFastStartupProfileBackup()
    {
        string profile = PowerShell7ProfilePath;
        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) return false;
        File.Copy(backup, profile, true);
        return true;
    }

    public static string RunProfileIdempotencySmoke()
    {
        return RunProfileIdempotencySmokePhase();
    }
}
