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

    private static bool RunUtf8JournalWriteParitySmokePhase(string ownerKey, Owner owner, Journal journal, string legacyText, byte[] newBytes, byte[] withBom)
    {
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        newBytes.CopyTo(withBom, 3);
        using var bom = new MemoryStream(withBom, writable: false);
        if (ReadBoundedJournalPayload(bom).Text != legacyText) return false;
        using var bomUi = new MemoryStream(withBom, writable: false);
        if (ReadBoundedJournalText(bomUi) != legacyText) return false;

        var tooLarge = journal with
        {
            Owned = new Dictionary<string, Owner>
            {
                [ownerKey] = owner with
                {
                    StartupCommand = new string('x', MaxJournalBytes)
                }
            }
        };
        try
        {
            _ = SerializeBoundedJournalBytes(tooLarge);
            return false;
        }
        catch (InvalidDataException) { }

        using var oversizedHashOnly =
            new MemoryStream(new byte[MaxJournalBytes + 1]);
        try
        {
            _ = ReadBoundedJournalBytes(oversizedHashOnly);
            return false;
        }
        catch (InvalidDataException) { }
        using var emptyHashOnly = new MemoryStream();
        try
        {
            _ = ReadBoundedJournalBytes(emptyHashOnly);
            return false;
        }
        catch (InvalidDataException) { }
        return true;
    }
}
