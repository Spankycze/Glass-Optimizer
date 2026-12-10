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
    // Lossy recovery applies ONLY to auxiliary outcomes. Active ownership
    // must be validated separately and carried across unchanged. Keep at
    // most the newest 128 valid feedback rows; an optional bad A2 sample
    // is dropped rather than keeping a real native restoration hostage.
    private static Journal RecoverValidLearning(Journal rows, out bool degraded)
    {
        // Most journals are already normalized from our last recovery. If
        // all surviving rows are newest-first with unique resource identity
        // and <=128 entries, avoid sorting and building LINQ iterators on
        // every leased AI scan. On ANY disorder/case collision/overflow,
        // use the unchanged stable legacy pipeline: latest duplicate wins,
        // equal timestamps preserve original order, oldest entries drop.
        Dictionary<string, FeedbackOutcome>? feedback = null;
        if (rows.Feedback is null)
            feedback = new(StringComparer.OrdinalIgnoreCase);
        else if (rows.Feedback.Count <= 128)
        {
            var candidate = new Dictionary<string, FeedbackOutcome>(
                rows.Feedback.Count, StringComparer.OrdinalIgnoreCase);
            DateTime previousUtc = DateTime.MaxValue;
            bool alreadyOrdered = true;
            foreach (var pair in rows.Feedback)
            {
                if (!IsValidPersistedFeedback(pair.Key, pair.Value)) continue;
                if (pair.Value.UpdatedUtc > previousUtc ||
                    !candidate.TryAdd(pair.Key, pair.Value))
                {
                    alreadyOrdered = false;
                    break;
                }
                previousUtc = pair.Value.UpdatedUtc;
            }
            if (alreadyOrdered) feedback = candidate;
        }
        feedback ??= (rows.Feedback ?? new Dictionary<string, FeedbackOutcome>())
            .Where(x => IsValidPersistedFeedback(x.Key, x.Value))
            .OrderByDescending(x => x.Value.UpdatedUtc)
            .DistinctBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Take(128)
            .ToDictionary(x => x.Key, x => x.Value,
                StringComparer.OrdinalIgnoreCase);

        // A2 references have no ordering or top-N rule: the former
        // Where/DistinctBy/ToDictionary pipeline simply accepted the first
        // valid case-insensitive identity. TryAdd does exactly that in one
        // bounded pass, including invalid-before-valid duplicate cases.
        var references = new Dictionary<string, ReferenceTrial>(
            rows.References?.Count ?? 0, StringComparer.OrdinalIgnoreCase);
        if (rows.References is not null)
            foreach (var pair in rows.References)
                if (IsValidPersistedReference(pair.Key, pair.Value))
                    references.TryAdd(pair.Key, pair.Value);

        degraded = feedback.Count != (rows.Feedback?.Count ?? 0) ||
                   references.Count != (rows.References?.Count ?? 0);
        return rows with { Feedback = feedback, References = references };
    }

    // JSON dictionaries deserialize with ordinal case-sensitive keys,
    // whereas Windows resource identity and our runtime owner maps use
    // OrdinalIgnoreCase. Refuse rather than silently overwrite colliding
    // owners when transferring JSON into the authoritative runtime map.
    // Loaded JSON dictionaries can contain case-only duplicate identities,
    // whereas the live owner map already uses OrdinalIgnoreCase. Validate
    // every owner once and only allocate a duplicate-key set for an untrusted
    // dictionary comparer. Keep the original <=64 owner hard bound.
    private static bool HasValidOwnedJournal(Dictionary<string, Owner>? owned)
    {
        if (owned is null || owned.Count > 64) return false;
        HashSet<string>? identities =
            ReferenceEquals(owned.Comparer, StringComparer.OrdinalIgnoreCase)
                ? null : new HashSet<string>(owned.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in owned)
        {
            if ((identities != null && !identities.Add(pair.Key)) ||
                !IsValidPersistedOwner(pair.Key, pair.Value))
                return false;
        }
        return true;
    }

    // Pure oracle parity against the old LINQ validation: case-only
    // duplicates in untrusted JSON, original count bound and actual owner
    // allowlist must all behave identically. No real journal/SCM/registry.
    internal static bool RunOwnedJournalValidationParitySmoke()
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

    // Owner telemetry is part of the durable recovery record, not trusted
    // optional feedback: NaN/Infinity/out-of-range samples must fail the
    // owner journal closed rather than influence native service recovery.
    private static bool HasValidOwnerTelemetry(Owner o)
    {
        DateTime nowUtc = DateTime.UtcNow;
        if (RustNativeCore.TryThirdPartyHasValidOwnerTelemetry(
            new RustNativeCore.ThirdPartyOwnerTelemetryNativeInput
            {
                FeedbackSamples = o.FeedbackSamples,
                HasBaselineCpu = (byte)(o.BaselineCpuPercent.HasValue ? 1 : 0),
                HasBaselineRam = (byte)(o.BaselineRamMiB.HasValue ? 1 : 0),
                HasMinCpu = (byte)(o.MinCpuPercent.HasValue ? 1 : 0),
                HasMaxCpu = (byte)(o.MaxCpuPercent.HasValue ? 1 : 0),
                HasMinRam = (byte)(o.MinRamMiB.HasValue ? 1 : 0),
                HasMaxRam = (byte)(o.MaxRamMiB.HasValue ? 1 : 0),
                LastSampleKind = (byte)o.LastFeedbackSampleUtc.Kind,
                Pending = (byte)(o.Pending ? 1 : 0),
                SumCpuPercent = o.SumCpuPercent,
                SumRamMiB = o.SumRamMiB,
                BaselineCpuPercent = o.BaselineCpuPercent ?? 0,
                BaselineRamMiB = o.BaselineRamMiB ?? 0,
                MinCpuPercent = o.MinCpuPercent ?? 0,
                MaxCpuPercent = o.MaxCpuPercent ?? 0,
                MinRamMiB = o.MinRamMiB ?? 0,
                MaxRamMiB = o.MaxRamMiB ?? 0,
                AppliedUtcTicks = o.AppliedUtc.Ticks,
                LastSampleUtcTicks = o.LastFeedbackSampleUtc.Ticks,
                NowUtcTicks = nowUtc.Ticks,
            },
            out bool nativeValid))
            return nativeValid;

        return o.FeedbackSamples is >= 0 and <= 3 &&
            double.IsFinite(o.SumCpuPercent) && o.SumCpuPercent >= 0 &&
            double.IsFinite(o.SumRamMiB) && o.SumRamMiB >= 0 &&
            (!o.BaselineCpuPercent.HasValue ||
                (double.IsFinite(o.BaselineCpuPercent.Value) &&
                 o.BaselineCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.BaselineRamMiB.HasValue ||
                (double.IsFinite(o.BaselineRamMiB.Value) &&
                 o.BaselineRamMiB.Value > 0)) &&
            (!o.MinCpuPercent.HasValue ||
                (double.IsFinite(o.MinCpuPercent.Value) &&
                 o.MinCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.MaxCpuPercent.HasValue ||
                (double.IsFinite(o.MaxCpuPercent.Value) &&
                 o.MaxCpuPercent.Value is >= 0 and <= 100)) &&
            (!o.MinRamMiB.HasValue ||
                (double.IsFinite(o.MinRamMiB.Value) && o.MinRamMiB.Value > 0)) &&
            (!o.MaxRamMiB.HasValue ||
                (double.IsFinite(o.MaxRamMiB.Value) && o.MaxRamMiB.Value > 0)) &&
            (o.LastFeedbackSampleUtc == default ||
                (o.LastFeedbackSampleUtc.Kind == DateTimeKind.Utc &&
                 o.LastFeedbackSampleUtc >= o.AppliedUtc &&
                 o.LastFeedbackSampleUtc <= nowUtc.AddMinutes(5))) &&
            (o.FeedbackSamples == 0 || !o.Pending);
    }


}
