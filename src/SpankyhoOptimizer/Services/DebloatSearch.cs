using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static class DebloatSearch
{
    // Czech users type queries without diacritics; fold both sides so
    // "media" still finds "Média". The fold is a pure function of the text, so
    // the folded rows are memoised: a filter pass over hundreds of rows repeats
    // the same field values for every keystroke.
    private const int MemoLimit = 4096;
    private static readonly Dictionary<string, string> folded = new(StringComparer.Ordinal);

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        string key = value.Trim();
        lock (folded)
        {
            if (folded.TryGetValue(key, out string? memo)) return memo;
            string result = Fold(key);
            if (folded.Count == MemoLimit) folded.Clear();
            folded.Add(key, result);
            return result;
        }
    }

    private static string Fold(string value)
    {
        string decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    public static bool Contains(string? haystack, string normalizedQuery) =>
        normalizedQuery.Length == 0 ||
        Normalize(haystack).Contains(normalizedQuery, StringComparison.Ordinal);
}
