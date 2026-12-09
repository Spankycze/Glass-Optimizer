using System.Text.RegularExpressions;
using System.Linq;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    // A module manifest is tens of kilobytes with its version line near the top,
    // so any native rule that first proves the whole text readable costs more
    // than this compiled pattern, which stops at the line it matches.
    [GeneratedRegex("<S S=\"(?:Error|Output)\">(.*?)</S>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ClixmlStreamNodeRegex();

    private static string CleanPowerShellMessage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        // The codec is the same pipeline the lines below spell out, over the units
        // of this message; it abstains when the text carries a NUL or a unit the
        // two case and whitespace models could read differently.
        if (RustNativeCore.TryCleanPowerShellMessage(text, out string cleaned)) return cleaned;
        string value = text.Trim();
        if (value.Contains("#< CLIXML", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("<Objs", StringComparison.OrdinalIgnoreCase))
        {
            var matches = ClixmlStreamNodeRegex().Matches(value);
            if (matches.Count > 0)
            {
                value = string.Join(Environment.NewLine,
                    matches.Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)));
            }
        }

        value = ClixmlHexEscapeRegex().Replace(value, string.Empty);
        value = value.Replace("#< CLIXML", string.Empty, StringComparison.OrdinalIgnoreCase);
        value = AnsiEscapeRegex().Replace(value, string.Empty);
        return value.Trim();
    }
}
