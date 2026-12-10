using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    internal static AiSystemActionHistoryEntry[] DecodeActionHistoryBytesPhase(byte[] bytes)
    {
        if (bytes.Length >= 4 &&
            bytes[0] == 0xFF && bytes[1] == 0xFE &&
            bytes[2] == 0x00 && bytes[3] == 0x00)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                new UTF32Encoding(bigEndian: false, byteOrderMark: false)
                    .GetString(bytes, 4, bytes.Length - 4)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 4 &&
            bytes[0] == 0x00 && bytes[1] == 0x00 &&
            bytes[2] == 0xFE && bytes[3] == 0xFF)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                new UTF32Encoding(bigEndian: true, byteOrderMark: false)
                    .GetString(bytes, 4, bytes.Length - 4)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
                Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)) ??
                Array.Empty<AiSystemActionHistoryEntry>();
        int start = bytes.Length >= 3 &&
            bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF
                ? 3 : 0;
        return JsonSerializer.Deserialize<AiSystemActionHistoryEntry[]>(
            bytes.AsSpan(start)) ?? Array.Empty<AiSystemActionHistoryEntry>();
    }
}
