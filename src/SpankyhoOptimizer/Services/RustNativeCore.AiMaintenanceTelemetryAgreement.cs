using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiMaintenanceTelemetryAgreementAbi = 0x000D5400;
    private static int _aiMaintenanceTelemetryAgreementAbi = -1;

    private static bool AiMaintenanceTelemetryAgreementAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiMaintenanceTelemetryAgreementAbi < 0)
                _aiMaintenanceTelemetryAgreementAbi =
                    Version >= AiMaintenanceTelemetryAgreementAbi ? 1 : 0;
            return _aiMaintenanceTelemetryAgreementAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_maintenance_telemetry_agreement(
        byte present, byte cpuValid, byte statusFresh, byte nowKind,
        byte statusGameActive, byte statusRealIdle, byte gameActive, byte realIdle,
        byte updatedKind, double statusLoadPercent, double cpuPercent);

    internal static bool TryAiMaintenanceTelemetryAgreement(
        bool present, bool cpuValid, bool statusFresh, DateTimeKind nowKind,
        bool statusGameActive, bool statusRealIdle, bool gameActive, bool realIdle,
        DateTimeKind updatedKind, double statusLoadPercent, double cpuPercent,
        out bool matches)
    {
        matches = false;
        if (!AiMaintenanceTelemetryAgreementAvailable)
            return false;
        try
        {
            int result = spanky_ai_maintenance_telemetry_agreement(
                (byte)(present ? 1 : 0),
                (byte)(cpuValid ? 1 : 0),
                (byte)(statusFresh ? 1 : 0),
                (byte)nowKind,
                (byte)(statusGameActive ? 1 : 0),
                (byte)(statusRealIdle ? 1 : 0),
                (byte)(gameActive ? 1 : 0),
                (byte)(realIdle ? 1 : 0),
                (byte)updatedKind,
                statusLoadPercent, cpuPercent);
            if (result is < 0 or > 1)
                return false;
            matches = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _aiMaintenanceTelemetryAgreementAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }
}
