using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class InstalledAppService
{

    private static string? ResolveLogoPhase(string? root, string? relative)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root)) return null;
            if (!string.IsNullOrWhiteSpace(relative))
            {
                string rel = Uri.UnescapeDataString(relative).Replace('/', Path.DirectorySeparatorChar);
                string candidate = Path.Combine(root, rel);
                if (File.Exists(candidate)) return candidate;

                string? directory = Path.GetDirectoryName(candidate);
                string extension = Path.GetExtension(candidate);
                string stem = Path.GetFileNameWithoutExtension(candidate);
                if (!string.IsNullOrWhiteSpace(directory) &&
                    !string.IsNullOrWhiteSpace(stem) && Directory.Exists(directory))
                {
                    string? resolved = Directory.EnumerateFiles(directory, stem + "*" + extension, SearchOption.TopDirectoryOnly)
                        .Select(path => new { Path = path, Score = LogoVariantScore(path) })
                        .OrderByDescending(x => x.Score)
                        .ThenBy(x => x.Path.Length)
                        .Select(x => x.Path)
                        .FirstOrDefault();
                    if (resolved is not null) return resolved;
                }
            }
            return TryConventionalLogoPath(root);
        }
        catch { return TryConventionalLogoPath(root); }
    }
}
