using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryAiPassiveRamEvaluate(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double benefitMiB, out int reason)
    {
        confirmed = false; benefitMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_evaluate(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double benefit, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 5) return false;
            confirmed = confirmedOut != 0; benefitMiB = benefit; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPassiveRamRegression(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double lostMiB, out int reason)
    {
        confirmed = false; lostMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_regression(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double lost, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 3) return false;
            confirmed = confirmedOut != 0; lostMiB = lost; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRamOutweighsCpu(
        bool ready, bool accepted, bool regressionConfirmed, out bool outweighs)
    {
        outweighs = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_ram_outweighs_cpu(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), (byte)(regressionConfirmed ? 1 : 0));
            if (result is < 0 or > 1) return false;
            outweighs = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
