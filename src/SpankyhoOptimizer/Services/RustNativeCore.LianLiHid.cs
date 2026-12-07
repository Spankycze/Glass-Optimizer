using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint LianLiHidAbi = 0x000D8800;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_set_all_fan_speed(int percent, out uint detailA, out uint detailB);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_set_fan_speed(int channel, int percent, out uint detailA, out uint detailB);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_set_all_motherboard_pwm(out uint detailA, out uint detailB);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_set_argb_sync(byte enabled, out uint detailA, out uint detailB);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_set_all_effect(
        byte mode, byte speed, byte direction, byte red, byte green, byte blue,
        int brightnessPercent, out uint detailA, out uint detailB);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_read_fan_rpms_retry([Out] int[] rpms, out uint detailA, out uint detailB);

    internal static int TryLianLiSetAllFanSpeed(int percent, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi) return -1;
        try
        {
            return spanky_lianli_set_all_fan_speed(percent, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryLianLiSetFanSpeed(int channel, int percent, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi) return -1;
        try
        {
            return spanky_lianli_set_fan_speed(channel, percent, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryLianLiSetAllMotherboardPwm(out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi) return -1;
        try
        {
            return spanky_lianli_set_all_motherboard_pwm(out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryLianLiSetArgbSync(bool enabled, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi) return -1;
        try
        {
            return spanky_lianli_set_argb_sync(enabled ? (byte)1 : (byte)0, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryLianLiSetAllEffect(
        byte mode, byte speed, byte direction, byte red, byte green, byte blue,
        int brightnessPercent, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi) return -1;
        try
        {
            return spanky_lianli_set_all_effect(
                mode, speed, direction, red, green, blue, brightnessPercent, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryLianLiReadFanRpmsWithRetry(int[] rpms, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || Version < LianLiHidAbi || rpms.Length < 4) return -1;
        try
        {
            return spanky_lianli_read_fan_rpms_retry(rpms, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }
}
