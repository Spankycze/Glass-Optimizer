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

    internal static bool RunOwnedJournalValidationParitySmokePhase()
    {
        DateTime at = new(2026, 10, 22, 13, 0, 0, DateTimeKind.Utc);
        static bool Legacy(Dictionary<string, Owner>? owners) =>
            owners is { Count: <= 64 } &&
            owners.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() ==
                owners.Count &&
            owners.All(x => IsValidPersistedOwner(x.Key, x.Value));
        var ordinal = new Dictionary<string, Owner>(StringComparer.Ordinal);
        var insensitive = new Dictionary<string, Owner>(
            StringComparer.OrdinalIgnoreCase);
        if (!HasValidOwnedJournal(ordinal) || !HasValidOwnedJournal(insensitive) ||
            HasValidOwnedJournal(null))
            return false;
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string IdFor(int i) =>
            $"CurrentUser|Registry64|Software\\Microsoft\\Windows\\CurrentVersion\\Run|Spotify{i}";
        for (int i = 0; i < 64; i++)
        {
            string id = IdFor(i);
            var owner = new Owner("startup", id, "spotify", at,
                true, false, "Spotify" + i.ToString(CultureInfo.InvariantCulture),
                @"C:\Apps\Spotify.exe", run, 256, false);
            string key = Key(owner.Kind, owner.Id);
            ordinal[key] = owner;
            insensitive[key] = owner;
            if (HasValidOwnedJournal(ordinal) != Legacy(ordinal) ||
                HasValidOwnedJournal(insensitive) != Legacy(insensitive))
                return false;
        }
        if (!HasValidOwnedJournal(ordinal) || !HasValidOwnedJournal(insensitive))
            return false;
        var extended = new Dictionary<string, Owner>(ordinal,
            StringComparer.Ordinal);
        extended[Key("startup", IdFor(64))] = ordinal[Key("startup", IdFor(0))] with
        {
            Id = IdFor(64), StartupName = "Spotify64"
        };
        if (HasValidOwnedJournal(extended) || Legacy(extended)) return false;

        var colliding = new Dictionary<string, Owner>(StringComparer.Ordinal)
        {
            [Key("startup", IdFor(0))] = ordinal[Key("startup", IdFor(0))],
            [Key("STARTUP", IdFor(0)).ToUpperInvariant()] =
                ordinal[Key("startup", IdFor(0))]
        };
        if (HasValidOwnedJournal(colliding) || Legacy(colliding)) return false;

        var malformed = new Dictionary<string, Owner>(StringComparer.OrdinalIgnoreCase)
        {
            [Key("startup", IdFor(0))] = ordinal[Key("startup", IdFor(0))] with
            {
                AppKey = "windows"
            }
        };
        return !HasValidOwnedJournal(malformed) &&
            !Legacy(malformed) &&
            !HasValidOwnedJournal(new Dictionary<string, Owner>
            {
                [Key("startup", IdFor(0))] = ordinal[Key("startup", IdFor(0))] with
                {
                    AppliedUtc = at.ToLocalTime()
                }
            });
    }
}

