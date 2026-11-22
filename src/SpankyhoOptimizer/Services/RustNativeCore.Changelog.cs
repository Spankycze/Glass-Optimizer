using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private enum ChangelogMode { Preview, Full, Index, Detail }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChangelogInput
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Text;
        public int Length, LineStart, Following;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChangelogEntry
    {
        public IntPtr Title, Body;
        public int TitleLength, BodyLength;
        public int Major, Minor, Build, Position, BodyStart, BodyEnd;

        internal readonly string TitleText => ReadChangelogText(Title, TitleLength);
        internal readonly string BodyText => ReadChangelogText(Body, BodyLength);
        internal readonly Version? ReleaseVersion => Major < 0 ? null : new Version(Major, Minor, Build);
    }

    // Explicit UTF-16 lengths preserve embedded NUL and unpaired surrogates.
    // [In] prevents LPWStr fields from being treated as native-owned output.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr spanky_changelog_create(ChangelogMode mode, int limit);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_changelog_feed(ChangelogSession handle, [In] ref ChangelogInput input);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_changelog_finish(ChangelogSession handle, int byteLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_changelog_get(ChangelogSession handle, int index, out ChangelogEntry entry);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_changelog_destroy(IntPtr handle);

    private sealed class ChangelogSession : SafeHandle
    {
        internal ChangelogSession(ChangelogMode mode, int limit = 1) : base(IntPtr.Zero, true)
        {
            if (!IsAvailable)
                throw new InvalidOperationException("NativeCore changelog parser unavailable.");
            SetHandle(spanky_changelog_create(mode, limit));
            if (IsInvalid)
                throw new InvalidOperationException("NativeCore could not create the changelog parser.");
        }

        public override bool IsInvalid => handle == IntPtr.Zero;

        protected override bool ReleaseHandle()
        {
            spanky_changelog_destroy(handle);
            return true;
        }

        internal void Feed(string text, int lineStart = 0, int following = 0)
        {
            var input = new ChangelogInput
            {
                Text = text, Length = text.Length, LineStart = lineStart, Following = following
            };
            if (spanky_changelog_feed(this, ref input) != 1)
                throw new InvalidOperationException("NativeCore rejected changelog input.");
        }

        internal int Finish(int byteLength = 0)
        {
            int count = spanky_changelog_finish(this, byteLength);
            return count >= 0 ? count : throw new InvalidOperationException("NativeCore could not finish the changelog.");
        }

        internal ChangelogEntry Read(int index)
        {
            if (spanky_changelog_get(this, index, out var entry) != 1)
                throw new InvalidOperationException("NativeCore could not read a changelog entry.");
            return entry;
        }
    }

    private static string ReadChangelogText(IntPtr pointer, int length) => length == 0
        ? string.Empty : Marshal.PtrToStringUni(pointer, length)!;

    internal static IReadOnlyList<BundledChangelogPreviewEntry> ChangelogPreview(TextReader reader, int limit)
    {
        using var session = new ChangelogSession(ChangelogMode.Preview, limit);
        while (reader.ReadLine() is { } line)
            session.Feed(line);
        var result = new BundledChangelogPreviewEntry[session.Finish()];
        for (int i = 0; i < result.Length; i++)
        {
            var entry = session.Read(i);
            result[i] = new(entry.TitleText, entry.BodyText, entry.ReleaseVersion!);
        }
        return result;
    }

    internal static IReadOnlyList<BundledChangelogSection> ChangelogSections(string source)
    {
        using var session = new ChangelogSession(ChangelogMode.Full);
        session.Feed(source);
        var result = new BundledChangelogSection[session.Finish()];
        for (int i = 0; i < result.Length; i++)
        {
            var entry = session.Read(i);
            result[i] = new(entry.TitleText, entry.BodyText, entry.ReleaseVersion, entry.Position);
        }
        return result;
    }

    internal static string ChangelogDetail(string body)
    {
        using var session = new ChangelogSession(ChangelogMode.Detail);
        session.Feed(body);
        session.Finish();
        return session.Read(0).BodyText;
    }

    internal static IReadOnlyList<BundledChangelogIndexEntry> ChangelogIndex(byte[] data)
    {
        using var session = new ChangelogSession(ChangelogMode.Index);
        // Preserve byte offsets without decoding body lines or StreamReader read-ahead.
        for (int at = 0; at < data.Length;)
        {
            int newline = Array.IndexOf(data, (byte)'\n', at);
            int end = newline < 0 ? data.Length : newline;
            int following = newline < 0 ? end : end + 1;
            string line = at == 0 || data[at] == (byte)'#'
                ? Encoding.UTF8.GetString(data, at, end - at) : string.Empty;
            session.Feed(line, at, following);
            at = following;
        }
        var result = new BundledChangelogIndexEntry[session.Finish(data.Length)];
        for (int i = 0; i < result.Length; i++)
        {
            var entry = session.Read(i);
            result[i] = new(entry.TitleText, entry.ReleaseVersion, entry.Position, entry.BodyStart, entry.BodyEnd);
        }
        return result;
    }
}
