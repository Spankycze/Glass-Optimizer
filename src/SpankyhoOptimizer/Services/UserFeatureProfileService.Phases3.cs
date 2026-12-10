using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    private static string ReadBoundedProfileJsonPhase(string path)
    {
        using var stream = new FileStream(path, FileMode.Open,
            FileAccess.Read, ProfileReadShare);
        bool lengthAllowed = RustNativeCore.TryIsProfileByteSizeAllowed(stream.Length, out bool nativeAllowed)
            ? nativeAllowed
            : stream.Length <= MaxProfileBytes;
        if (!lengthAllowed)
            throw new InvalidDataException("Feature profile exceeds safe byte limit.");
        using var content = new MemoryStream((int)stream.Length);
        byte[] buffer = new byte[4096];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            long nextLength = content.Length + read;
            bool nextAllowed = RustNativeCore.TryIsProfileByteSizeAllowed(nextLength, out bool nativeNextAllowed)
                ? nativeNextAllowed
                : nextLength <= MaxProfileBytes;
            if (!nextAllowed)
                throw new InvalidDataException("Feature profile grew beyond safe byte limit.");
            content.Write(buffer, 0, read);
        }
        ReadOnlySpan<byte> raw = content.GetBuffer().AsSpan(0, (int)content.Length);
        if (RustNativeCore.TryValidateRawProfileUtf8(raw, out int statusCode, out int bomOffset))
        {
            if (statusCode == RustNativeCore.ProfileRawTooLarge)
                throw new InvalidDataException("Feature profile exceeds safe byte limit.");
            if (statusCode == RustNativeCore.ProfileRawInvalidUtf8)
                throw new DecoderFallbackException("Feature profile contains invalid UTF-8 bytes.");
            return StrictProfileUtf8.GetString(raw.Slice(bomOffset));
        }
        string json = StrictProfileUtf8.GetString(
            content.GetBuffer(), 0, (int)content.Length);
        return json.Length != 0 && json[0] == '\uFEFF' ? json[1..] : json;
    }
}

