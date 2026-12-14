using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static class FaultInjectionService
{
    private static readonly string? Raw = Environment.GetEnvironmentVariable("SPANKY_FAULTS");
    private static readonly Dictionary<string, string> Rules = Parse(Raw);

    internal static async ValueTask InjectAsync(string point, CancellationToken token = default)
    {
        if (!TryResolveRule(point, out string kind, out string arg, out string rule))
            return;

        switch (kind)
        {
            case "delay":
                await Task.Delay(ParseDurationMs(arg, 100), token).ConfigureAwait(false);
                break;

            case "timeout":
                await Task.Delay(ParseDurationMs(arg, 50), token).ConfigureAwait(false);
                throw new TimeoutException($"Injected timeout at '{point}'.");

            default:
                ThrowImmediateRule(point, kind, arg, rule, token);
                break;
        }
    }

    internal static void ThrowIfInjected(string point)
    {
        if (!TryResolveRule(point, out string kind, out string arg, out string rule))
            return;

        switch (kind)
        {
            case "delay":
                Thread.Sleep(ParseDurationMs(arg, 100));
                break;

            case "timeout":
                Thread.Sleep(ParseDurationMs(arg, 50));
                throw new TimeoutException($"Injected timeout at '{point}'.");

            default:
                ThrowImmediateRule(point, kind, arg, rule, CancellationToken.None);
                break;
        }
    }

    private static bool TryResolveRule(string point, out string kind, out string arg, out string rule)
    {
        if (Rules.Count == 0 ||
            (!Rules.TryGetValue(point, out string? found) && !Rules.TryGetValue("*", out found)))
        {
            kind = arg = rule = string.Empty;
            return false;
        }

        rule = found;
        string[] parts = rule.Split(':', 2, StringSplitOptions.TrimEntries);
        kind = parts[0].ToLowerInvariant();
        arg = parts.Length > 1 ? parts[1] : string.Empty;
        return true;
    }

    private static int ParseDurationMs(string arg, int fallbackMs) =>
        Math.Clamp(int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) ? ms : fallbackMs, 0, 30_000);

    private static void ThrowImmediateRule(string point, string kind, string arg, string rule, CancellationToken token)
    {
        switch (kind)
        {
            case "cancel":
                throw new OperationCanceledException($"Injected cancellation at '{point}'.", token);

            case "denied":
                throw new UnauthorizedAccessException($"Injected access denied at '{point}'.");

            case "exception":
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(arg)
                    ? $"Injected exception at '{point}'."
                    : arg);

            default:
                throw new InvalidOperationException($"Unknown fault injection rule '{rule}' for '{point}'.");
        }
    }

    private static Dictionary<string, string> Parse(string? raw)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (string item in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = item.IndexOf('=');
            if (eq <= 0 || eq == item.Length - 1)
                continue;
            result[item[..eq].Trim()] = item[(eq + 1)..].Trim();
        }
        return result;
    }
}
