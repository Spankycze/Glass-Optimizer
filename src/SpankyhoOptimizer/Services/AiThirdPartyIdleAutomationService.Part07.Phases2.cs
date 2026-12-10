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

    internal static bool RunBoundedJournalByteSliceSmokePhase()
    {
        byte[] prefix = new byte[17 + 4097];
        Array.Fill(prefix, (byte)'p', 0, 17);
        Array.Fill(prefix, (byte)'z', 17, 4097);
        using (var positioned = new MemoryStream(prefix, writable: false))
        {
            positioned.Position = 17;
            ArraySegment<byte> slice = ReadBoundedJournalBytes(positioned);
            if (slice.Count != 4097 ||
                !slice.AsSpan().SequenceEqual(prefix.AsSpan(17)) ||
                !SHA256.HashData(slice.AsSpan()).AsSpan()
                    .SequenceEqual(SHA256.HashData(prefix.AsSpan(17))))
                return false;
        }
        using var invalid = new MemoryStream(
            new byte[] { (byte)'{', 0xFF, (byte)'}' }, writable: false);
        try
        {
            DecodeBoundedJournalText(ReadBoundedJournalBytes(invalid));
            return false;
        }
        catch (DecoderFallbackException) { }
        return true;
    }
}
