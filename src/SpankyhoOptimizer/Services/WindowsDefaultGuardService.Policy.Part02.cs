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
    // Pure regression: synthetic objects only, no registry, filesystem or services.
    public static string RunPolicySmoke()
    {
        CheckPolicyCancelledProbes();
        var byName = Rules.ToDictionary(r => r.Name, StringComparer.Ordinal);
        CheckPolicyRegistryCases(byName);
        var at = CheckPolicyTimingCases();
        CheckPolicyBackupEvidenceCases(at, byName);
        CheckPolicyConsentCases();
        return "WINDOWS_DEFAULT_GUARD_POLICY_SMOKE_OK groups=8 rules=11 noWindowsWrites=true";
    }

    private static RegistryValueKind? GetValueKindSafe(this RegistryKey key, string name)
    {
        try { return key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) ?
            key.GetValueKind(name) : null; }
        catch (IOException) { return null; }
    }

    // The native point read answers value, type and absence with one key open and
    // one query, while GetValueKindSafe above enumerates every value name of the
    // key merely to prove this one name is present. A key the native core could
    // not open, or a value whose bytes contradict its declared type, is no
    // verdict at all, so the managed reader stays in charge there rather than an
    // unreadable key being mistaken for a deleted setting.
    private static (bool KeyExists, object? Current, RegistryValueKind? Kind) ReadRuleValue(Rule rule)
    {
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            rule.Hive, RegistryView.Registry64, rule.Key, rule.Name);
        if (reading is { } answer)
            return answer.Present
                ? (true, answer.Value, (RegistryValueKind)answer.Kind)
                : (true, null, null);
        using RegistryKey hive = RegistryKey.OpenBaseKey(rule.Hive, RegistryView.Registry64);
        using RegistryKey? key = hive.OpenSubKey(rule.Key, writable: false);
        return (key != null,
            key?.GetValue(rule.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
            key?.GetValueKindSafe(rule.Name));
    }
}
