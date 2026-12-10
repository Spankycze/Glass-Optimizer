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

    private static Journal? DeserializeJournalStrictPhase(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            MaxDepth = 32,
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("AI owner journal root is not an object");

        var rootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool ownedPresent = false;
        foreach (JsonProperty prop in document.RootElement.EnumerateObject())
        {
            if (!rootNames.Add(prop.Name))
                throw new InvalidDataException("Duplicate AI journal root property");
            if (!prop.NameEquals("Owned")) continue;
            ownedPresent = true;
            if (prop.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("AI owner journal entries must be an object");
            var owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonProperty entry in prop.Value.EnumerateObject())
            {
                if (owners.Count >= 64 || !owners.Add(entry.Name))
                    throw new InvalidDataException(
                        "Duplicate or excessive AI owner identity in JSON");
                if (entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("AI owner value must be an object");
                // Duplicate/case-variant fields within a single owner could
                // also change e.g. Id/Kind/Pending during deserialization.
                var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty field in entry.Value.EnumerateObject())
                    if (!fields.Add(field.Name))
                        throw new InvalidDataException(
                            "Duplicate field in AI owner identity JSON");
            }
        }
        if (!ownedPresent)
            throw new InvalidDataException("AI owner journal has no Owned section");
        return document.RootElement.Deserialize<Journal>();
    }
}

