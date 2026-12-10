using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class LianLiSlInfinityService
{

    private static int[] ReadFanRpmsCorePhase(SafeFileHandle handle)
    {
        // The whole tachometer transaction is one native read on the handle
        // this method already owns. Stage codes 2..=7 say which refusal the
        // driver gave, so the caller-visible text stays exactly as before;
        // -1 means this build has no native read and the managed transaction
        // below runs instead.
        int[] nativeRpms = new int[4];
        int stage = RustNativeCore.TryLianLiReadFanRpms(
            handle.DangerousGetHandle(), nativeRpms, out uint detailA, out uint detailB);
        if (stage == 1) return nativeRpms;
        if (stage >= 2) throw CreateFanReadFailure(stage, detailA, detailB);

        if (!TryGetCaps(handle, out HidCaps caps) || caps.InputReportByteLength <= 0)
            throw new InvalidOperationException("Lian Li HID rozhraní nemá Input Report.");

        var query = new byte[65];
        query[0] = 0xE0;
        query[1] = 0x50;
        query[2] = 0x00;
        SendFeatureReport(handle, query);
        System.Threading.Thread.Sleep(20);

        byte[] input = new byte[caps.InputReportByteLength];
        input[0] = 0xE0;
        if (!HidD_GetInputReport(handle, input, input.Length))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Lian Li RPM Input Report selhal.");

        int payloadOffset = input.Length >= 9 ? 1 : 0;
        if (input.Length - payloadOffset < 8)
            throw new InvalidOperationException($"Lian Li RPM report je krátký ({input.Length} B).");

        var rpm = new int[4];
        for (int i = 0; i < 4; i++)
        {
            int offset = payloadOffset + i * 2;
            int value = (input[offset] << 8) | input[offset + 1];
            if (value < 0 || value > 6000)
                throw new InvalidOperationException($"Lian Li RPM report obsahuje neplatnou hodnotu {value} na kanálu {i + 1}.");
            rpm[i] = value;
        }

        return rpm;
    }
}

