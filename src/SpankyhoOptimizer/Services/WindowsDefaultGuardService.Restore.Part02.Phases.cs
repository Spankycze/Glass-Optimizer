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

    private static bool ShouldRestorePhase(Rule rule, object? raw, RegistryValueKind? kind)
    {
        if (raw == null || kind == null || !IsExpectedKind(rule, kind.Value)) return false;
        // Only remove overrides whose registry type is understood and recoverable.
        // Corrupt/unexpected value types are reported as unverified, NEVER deleted.
        if (rule.GroupId == "app-shutdown")
            return kind == RegistryValueKind.String; // Known user override; Windows uses missing value.
        if (rule.GroupId == "gpu-tdr")
            return kind == RegistryValueKind.DWord; // Driver timeout override, normally REG_DWORD.
        if (rule.Name == "SvcHostSplitThresholdInKB")
            return raw is int threshold && unchecked((uint)threshold) == uint.MaxValue;
            // Only undo the confirmed 0xFFFFFFFF service-grouping tweak, not normal Windows values.
        if (rule.GroupId == "service-shutdown")
            return kind == RegistryValueKind.String &&
                !string.Equals(Convert.ToString(raw, CultureInfo.InvariantCulture), ServiceShutdownDefaultText, StringComparison.Ordinal);
        if (rule.AnyOverride) return kind == RegistryValueKind.DWord;
        if (rule.GroupId == "fullscreen" && kind != RegistryValueKind.DWord) return false;
        if (rule.GroupId is "gpu-priority" or "mmcss-defaults" or "memory-defaults")
        {
            if (kind != RegistryValueKind.DWord) return false;
            long expected = rule.GroupId switch
            {
                "gpu-priority" => 8,
                "mmcss-defaults" => 20,
                _ => 0
            };
            return Convert.ToInt64(raw, CultureInfo.InvariantCulture) != expected;
        }
        string text = Convert.ToString(raw, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (rule.BadValue != null) return string.Equals(text, rule.BadValue, StringComparison.Ordinal);
        return rule.BadAtMost.HasValue &&
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) &&
            ms >= 0 && ms <= rule.BadAtMost;
    }
}
