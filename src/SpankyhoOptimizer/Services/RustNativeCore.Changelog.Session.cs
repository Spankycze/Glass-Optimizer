using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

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
}

