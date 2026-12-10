using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunStartupSearchSpanParityPhase()
    {
        var cases = new (string? Name, string? Command,
            string? FilePath, string? Publisher)[]
        {
            (null, null, null, null),
            ("", "", "", ""),
            ("steam", "exe", "", ""),
            ("STEAM", "EXE", @"C:\steam.exe", "Valve"),
            ("a b", " c", "D E", " F "),
            ("é É e", "Türk İ i", "Σ σ ς", "😀 Rocket"),
            ("Dropbox", "Windows updater", @"C:\Spaces\app launcher.exe",
                "A S U S"),
            (new string('x', BackgroundStartupSearchPolicy.ScratchCharacters - 3),
                "", "", ""),
            (new string('x', BackgroundStartupSearchPolicy.ScratchCharacters - 2),
                "", "", ""),
            ("short", new string('q', 8192), "last", "vendor")
        };
        string[] tokens = { "", " ", "  ", "m e", "E C", "x", "xx",
            "steam", "EXE", "valve", "no-match", "app launcher",
            "Türk", "İ", "i", "é", "Σ", "σ", "ς", "😀",
            "Windows updater", "q", "last vendor", "  F " };
        Span<char> scratch = stackalloc char[
            BackgroundStartupSearchPolicy.ScratchCharacters];
        foreach (var sample in cases)
        {
            string legacy = BackgroundStartupSearchPolicy.BuildSearchText(
                sample.Name, sample.Command, sample.FilePath, sample.Publisher);
            ReadOnlySpan<char> formatted = BackgroundStartupSearchPolicy.FormatInto(
                sample.Name, sample.Command, sample.FilePath, sample.Publisher,
                scratch);
            if (legacy.Length <= scratch.Length)
            {
                if (!formatted.SequenceEqual(legacy.AsSpan())) return false;
            }
            else if (!formatted.IsEmpty) return false;
            foreach (string token in tokens)
            {
                bool legacyMatch = legacy.Contains(token,
                    StringComparison.OrdinalIgnoreCase);
                bool current = BackgroundStartupSearchPolicy.MatchesFields(
                    sample.Name, sample.Command, sample.FilePath,
                    sample.Publisher, new[] { token });
                if (legacyMatch != current) return false;
            }
            foreach (string[] combined in new[]
            {
                new[] { "not-found", "m e" },
                new[] { "not-found", "no-match" },
                new[] { "not-found", " ", "steam" },
                Array.Empty<string>()
            })
            {
                bool legacyMatch = combined.Any(t => legacy.Contains(t,
                    StringComparison.OrdinalIgnoreCase));
                bool current = BackgroundStartupSearchPolicy.MatchesFields(
                    sample.Name, sample.Command, sample.FilePath,
                    sample.Publisher, combined);
                if (legacyMatch != current) return false;
            }
        }
        return true;
    }
}

