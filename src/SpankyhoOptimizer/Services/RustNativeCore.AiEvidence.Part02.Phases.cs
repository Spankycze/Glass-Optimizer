using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static AiItemEvidence ToEvidencePhase(AiSystemRuntimeItemState state)
    {
        EncodeDateTime(state.LastBenefitVerifiedUtc, out long proofTicks, out byte proofKind);
        EncodeDateTime(state.CooldownUntilUtc, out long cooldownTicks, out byte cooldownKind);
        EncodeDateTime(state.FeatureLastConfirmedUseUtc, out long useTicks, out byte useKind);
        EncodeDateTime(state.FeatureLastObservedUtc, out long obsTicks, out byte obsKind);
        return new AiItemEvidence
        {
            Kind = state.Kind,
            Id = state.Id,
            BlockedReason = state.BlockedReason,
            LastAction = state.LastAction,
            PendingMutation = state.PendingMutation,
            BenefitAbs = state.LastVerifiedBenefitAbsolute,
            BenefitPercent = state.LastVerifiedBenefitPercent,
            RamMiB = state.LastVerifiedAvailableRamBenefitMiB ?? double.NaN,
            ProofTicks = proofTicks,
            CooldownTicks = cooldownTicks,
            FeatUseTicks = useTicks,
            FeatObsTicks = obsTicks,
            ProofKind = proofKind,
            CooldownKind = cooldownKind,
            FeatUseKind = useKind,
            FeatObsKind = obsKind,
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            PerformanceVerified = (byte)(state.PerformanceVerified ? 1 : 0),
            Present = 1,
            FeatureUsage = (int)state.FeatureObservedUsage,
            Rollbacks = state.Rollbacks,
            FailedTrials = state.FailedBenefitTrials,
            VerificationSamples = state.VerificationSamples,
            FeatureObservationSamples = state.FeatureObservationSamples,
        };
    }
}

