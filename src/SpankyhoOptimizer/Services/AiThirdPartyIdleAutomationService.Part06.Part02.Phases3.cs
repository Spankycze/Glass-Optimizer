using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private static ArraySegment<byte> ReadBoundedJournalBytesPhase(Stream source, int initialCapacity)
    {
        using var output = new MemoryStream(initialCapacity);
        Span<byte> buffer = stackalloc byte[4096];
        while (true)
        {
            int n = source.Read(buffer);
            if (n == 0) break;
            if (output.Length + n > MaxJournalBytes)
                throw new InvalidDataException("AI app owner journal exceeded safe byte limit");
            output.Write(buffer[..n]);
        }
        if (output.Length == 0)
            throw new InvalidDataException("Empty AI app owner journal");
        // MemoryStream's exposable backing buffer survives Dispose.
        // Retain only the actual byte count, never its larger capacity:
        // otherwise a SHA digest could silently include uninitialized
        // capacity bytes and misidentify a valid ownership journal.
        return new ArraySegment<byte>(
            output.GetBuffer(), 0, checked((int)output.Length));
    }
}
