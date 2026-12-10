using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static OriginalValue[] ParseJournalPhase(JsonDocument document)
    {
        using (document)
        {
            JsonElement array = document.RootElement;
            if (array.ValueKind != JsonValueKind.Array ||
                array.GetArrayLength() is 0 or > 1024)
                throw new InvalidDataException("Audio Enhancements ownership journal has invalid count.");

            var entries = new List<OriginalValue>(array.GetArrayLength());
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JsonElement element in array.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Audio Enhancements journal entry must be an object.");
                var fields = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonProperty field in element.EnumerateObject())
                {
                    if (!fields.Add(field.Name) ||
                        field.Name is not ("Path" or "Existed" or "Value"))
                        throw new InvalidDataException("Audio Enhancements journal has duplicate or unexpected fields.");
                }
                if (fields.Count != 3 ||
                    !element.TryGetProperty("Path", out JsonElement pathElement) ||
                    pathElement.ValueKind != JsonValueKind.String ||
                    !element.TryGetProperty("Existed", out JsonElement existedElement) ||
                    existedElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                    !element.TryGetProperty("Value", out JsonElement valueElement) ||
                    valueElement.ValueKind != JsonValueKind.Number ||
                    !valueElement.TryGetInt32(out int originalValue))
                    throw new InvalidDataException("Audio Enhancements journal has missing or invalid original values.");

                if (!existedElement.GetBoolean() && originalValue != 0)
                    throw new InvalidDataException(
                        "Audio Enhancements journal has an inconsistent missing original.");
                string? path = pathElement.GetString();
                if (!AudioEnhancementsOwnershipPolicy.IsTrustedEndpointPath(path) ||
                    !seenPaths.Add(path!))
                    throw new InvalidDataException("Audio Enhancements journal contains an unsafe or duplicate endpoint.");
                entries.Add(new OriginalValue(path!, existedElement.GetBoolean(), originalValue));
            }
            return entries.ToArray();
        }
    }
}
