using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class LianLiSlInfinityService
{
    private static byte[] BuildRgbColorReport(int channel, byte red, byte green, byte blue, int fanCount = 4)
    {
        byte[] report = new byte[353];
        report[0] = 0xE0;
        report[1] = (byte)(0x30 + channel);
        fanCount = Math.Clamp(fanCount, 1, 4);
        int ledsPerFan = channel % 2 == 0 ? 8 : 12;
        int totalLeds = fanCount * ledsPerFan;
        for (int led = 0; led < totalLeds; led++)
        {
            int offset = 2 + led * 3;
            report[offset] = red;
            report[offset + 1] = blue; // wire order is R,B,G
            report[offset + 2] = green;
        }
        return report;
    }

    private static byte[] BuildRgbCommitReport(int channel, byte mode, byte speed, byte direction, byte brightness)
    {
        byte[] report = new byte[65];
        report[0] = 0xE0;
        report[1] = (byte)(0x10 + channel);
        report[2] = mode;
        report[3] = speed;
        report[4] = direction;
        report[5] = brightness;
        return report;
    }

    private static byte NormalizeEffectSpeed(byte speed)
    {
        return speed switch
        {
            0 => 0x02,
            1 => 0x01,
            2 => 0x00,
            3 => 0xFE,
            _ => speed
        };
    }

    private static byte MapBrightness(int percent)
    {
        if (percent <= 0) return 0x08;
        if (percent <= 25) return 0x03;
        if (percent <= 50) return 0x02;
        if (percent <= 75) return 0x01;
        return 0x00;
    }

    private static SafeFileHandle OpenController()
    {
        string path = FindControllerPath()
            ?? throw new InvalidOperationException("Lian Li SL-Infinity controller 0CF2:A102 nebyl nalezen.");

        SafeFileHandle handle = CreateFile(
            path,
            GenericRead | GenericWrite,
            FileShareRead | FileShareWrite,
            IntPtr.Zero,
            OpenExisting,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Nelze otevřít Lian Li HID controller.");
        return handle;
    }

    private static void WriteOutputReport(SafeFileHandle handle, byte[] report)
    {
        if (!TryGetCaps(handle, out HidCaps caps) || caps.OutputReportByteLength <= 0)
            throw new InvalidOperationException("Lian Li HID rozhraní nemá Output Report.");

        int transportLength = caps.OutputReportByteLength;
        if (report.Length > transportLength)
            throw new InvalidOperationException($"Lian Li Output Report je moc dlouhý ({report.Length}>{transportLength}).");

        byte[] wire = report.Length == transportLength ? report : new byte[transportLength];
        if (!ReferenceEquals(wire, report)) Buffer.BlockCopy(report, 0, wire, 0, report.Length);

        bool ok = WriteFile(handle, wire, wire.Length, out int written, IntPtr.Zero);
        int error = Marshal.GetLastWin32Error();
        if (!ok || written != wire.Length)
            throw new Win32Exception(error, $"Lian Li Output Report selhal ({written}/{wire.Length}, win32={error}).");
    }

    private static void SendFeatureReport(SafeFileHandle handle, byte[] report)
    {
        if (!TryGetCaps(handle, out HidCaps caps) || caps.FeatureReportByteLength <= 0)
            throw new InvalidOperationException("Lian Li HID rozhraní nemá Feature Report.");

        int transportLength = caps.FeatureReportByteLength;
        byte[] wire = new byte[transportLength];
        Buffer.BlockCopy(report, 0, wire, 0, Math.Min(report.Length, wire.Length));
        if (!HidD_SetFeature(handle, wire, wire.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Lian Li Feature Report selhal ({wire.Length} B).");
    }

    public static int[] ReadFanRpms()
    {
        int[] nativeRpms = new int[4];
        int stage = RustNativeCore.TryLianLiReadFanRpmsWithRetry(nativeRpms, out uint detailA, out uint detailB);
        if (stage == 1) return nativeRpms;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        return WithControllerRetry(ReadFanRpmsCore);
    }


}
