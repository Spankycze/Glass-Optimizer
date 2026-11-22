using System;
using System.Collections.Generic;
using System.Text;

namespace SpankyhoOptimizer.Services;

internal sealed record BundledChangelogSection(string Title, string Body, Version? ReleaseVersion, int Position);

internal sealed record BundledChangelogPreviewEntry(string Title, string Detail, Version ReleaseVersion);

internal static class BundledChangelogParser
{
    // Keep file decoding/streaming here; NativeCore retains only the bounded
    // newest unique versions and the current section's first detail/bullet.
    internal static IReadOnlyList<BundledChangelogPreviewEntry> NewestPreviewFromFile(
        string path, int maxEntries)
    {
        if (!System.IO.File.Exists(path))
            return Array.Empty<BundledChangelogPreviewEntry>();
        using var reader = new System.IO.StreamReader(path, Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true, bufferSize: 16 * 1024);
        return RustNativeCore.ChangelogPreview(reader, maxEntries);
    }

    internal static IReadOnlyList<BundledChangelogSection> NewestFirst(string source) =>
        RustNativeCore.ChangelogSections(source);

    internal static string PreviewDetail(BundledChangelogSection section) =>
        RustNativeCore.ChangelogDetail(section.Body);
}
