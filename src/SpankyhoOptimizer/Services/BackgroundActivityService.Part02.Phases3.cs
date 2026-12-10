using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static string[] ReplacePreferenceKeysPhase(IEnumerable<string> features, BackgroundAppPreference preference, string keepKey, string unusedKey)
    {
        if (features is string[] keys)
        {
            int keepCount = 0;
            foreach (string existing in keys)
                if (!existing.Equals(keepKey, StringComparison.OrdinalIgnoreCase) &&
                    !existing.Equals(unusedKey, StringComparison.OrdinalIgnoreCase))
                    keepCount++;
            bool append = preference is BackgroundAppPreference.Keep or
                BackgroundAppPreference.Unused;
            var result = new string[keepCount + (append ? 1 : 0)];
            int index = 0;
            foreach (string existing in keys)
                if (!existing.Equals(keepKey, StringComparison.OrdinalIgnoreCase) &&
                    !existing.Equals(unusedKey, StringComparison.OrdinalIgnoreCase))
                    result[index++] = existing;
            if (preference == BackgroundAppPreference.Keep) result[index] = keepKey;
            else if (preference == BackgroundAppPreference.Unused)
                result[index] = unusedKey;
            return result;
        }
        var updated = new List<string>();
        foreach (string existing in features)
            if (!existing.Equals(keepKey, StringComparison.OrdinalIgnoreCase) &&
                !existing.Equals(unusedKey, StringComparison.OrdinalIgnoreCase))
                updated.Add(existing);
        if (preference == BackgroundAppPreference.Keep) updated.Add(keepKey);
        else if (preference == BackgroundAppPreference.Unused) updated.Add(unusedKey);
        return updated.ToArray();
    }
}
