using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private static byte[] EncodeStartupLocator(StartupEntry entry)
    {
        using var ms = new MemoryStream(128);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.Hive);
        ms.Write(lenBuf);
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, (int)entry.View);
        ms.Write(lenBuf);
        WriteOptUtf8(ms, entry.Id, lenBuf);
        WriteOptUtf8(ms, entry.Name, lenBuf);
        WriteOptUtf8(ms, entry.RunPath, lenBuf);
        WriteOptUtf8(ms, entry.SourceKind, lenBuf);
        WriteOptUtf8(ms, entry.SourceId, lenBuf);
        return ms.ToArray();
    }

    private static void WriteOptUtf8(MemoryStream ms, string? value, Span<byte> lenBuf)
    {
        if (value is null)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, uint.MaxValue);
            ms.Write(lenBuf);
            return;
        }
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)bytes.Length);
        ms.Write(lenBuf);
        ms.Write(bytes);
    }

    internal static bool TrySameBgStartupLocator(StartupEntry expected, StartupEntry current, out bool same)
    {
        same = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            byte[] expBytes = EncodeStartupLocator(expected);
            byte[] curBytes = EncodeStartupLocator(current);
            int verdict = spanky_ai_ops_bg_same_startup_locator(
                expBytes, (nuint)expBytes.Length, curBytes, (nuint)curBytes.Length);
            if (verdict is not (0 or 1))
                return false;
            same = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinMonotonicInterval(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_monotonic_interval(
                lastStamp, nowStamp, frequency, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryShouldRunMonotonicDeepScan(
        long lastStamp,
        long nowStamp,
        long frequency,
        TimeSpan interval,
        out bool shouldRun,
        out long newStamp)
    {
        shouldRun = false;
        newStamp = lastStamp;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_should_run_monotonic_deep_scan(
                lastStamp, nowStamp, frequency, interval.Ticks, out newStamp);
            if (verdict is not (0 or 1))
                return false;
            shouldRun = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsWithinRecentInterval(
        DateTime lastUtc,
        DateTime nowUtc,
        TimeSpan interval,
        out bool within)
    {
        within = false;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_is_within_recent_interval(
                lastUtc.Ticks, nowUtc.Ticks, interval.Ticks);
            if (verdict is not (0 or 1))
                return false;
            within = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyAiOpsItemKind(string? kind, out int kindCode)
    {
        kindCode = AiOpsItemKindUnknown;
        if (!AiResourceOpsAvailable)
            return false;
        try
        {
            int verdict = spanky_ai_ops_classify_item_kind(kind);
            if (verdict is < 0 or > 3)
                return false;
            kindCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiResourceOpsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }


}
