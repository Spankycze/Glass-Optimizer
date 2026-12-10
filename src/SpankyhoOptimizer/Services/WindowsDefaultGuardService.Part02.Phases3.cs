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

    public static IReadOnlyList<Finding> ScanReadOnlyPhase(CancellationToken token = default,
        bool includeNetworkObservation = true)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return [];
        var approved = ReadApprovals();
        var findings = new List<Finding>(Rules.Length);
        foreach (var rule in Rules)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                (bool keyExists, object? current, RegistryValueKind? kind) = ReadRuleValue(rule);
                bool knownType = keyExists && (kind == null || IsExpectedKind(rule, kind.Value));
                bool match = knownType && ShouldRestore(rule, current, kind);
                string currentLabel = FormatReadOnlyValue(rule, keyExists, current, kind);
                findings.Add(new(rule.GroupId, rule.Name,
                    currentLabel, approved.Contains(rule.GroupId), match));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                // Unknown is not the same as a confirmed change; never repair on failed detection.
                LogService.Info("default-guard", "Scan unavailable: " + rule.Name + " " + e.GetType().Name);
                findings.Add(new(rule.GroupId, rule.Name, "(nezjištěno)", approved.Contains(rule.GroupId), false));
            }
        }
        token.ThrowIfCancellationRequested();
        if (!includeNetworkObservation) return findings;
        try
        {
            string? property = NativeNicTuningService.ReadRealtekGreenEthernetStatus(token);
            token.ThrowIfCancellationRequested();
            string state = property ?? "(nepodporováno)";
            bool wrong = property == "Enabled";
            findings.Add(new("green-ethernet", "Green Ethernet", state,
                approved.Contains("green-ethernet"), wrong));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Info("default-guard", "Green Ethernet read unavailable: " + ex.GetType().Name);
            findings.Add(new("green-ethernet", "Green Ethernet", "(nezjištěno)",
                approved.Contains("green-ethernet"), false));
        }
        return findings;
    }
}

