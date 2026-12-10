using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Direct USB HID control for the Lian Li UNI FAN SL-Infinity hub (0CF2:A102).
/// No L-Connect runtime dependency. Protocol values are clean-room implemented
/// from public SL-Infinity HID documentation.
/// </summary>
public static partial class LianLiSlInfinityService
{
    public const ushort VendorId = 0x0CF2;
    public const ushort ProductId = 0xA102;
    public const int PhysicalFanChannels = 4;
    public const int RgbChannels = 8;
    public const int MinimumRpm = 200;
    public const int MaximumRpm = 2100;
    public const int MinimumSafeRpm = 500;
    public const int MinimumSafePercent = 16;

    public sealed record ControllerInfo(bool Present, string? DevicePath, string DisplayName);

    public static ControllerInfo Detect()
    {
        string? path = FindControllerPath();
        return new ControllerInfo(path != null, path, path != null
            ? "Lian Li UNI FAN SL-Infinity"
            : "Lian Li SL-Infinity controller nenalezen");
    }
    public static void SetAllFanSpeed(int percent)
    {
        percent = Math.Clamp(percent, MinimumSafePercent, 100);
        int stage = RustNativeCore.TryLianLiSetAllFanSpeed(percent, out uint detailA, out uint detailB);
        if (stage == 1) return;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        WithControllerRetry(handle =>
        {
            for (int channel = 0; channel < PhysicalFanChannels; channel++)
                WriteFanSpeed(handle, channel, percent);
        });
    }

    public static void SetFanSpeed(int channel, int percent)
    {
        ValidateFanChannel(channel);
        percent = Math.Clamp(percent, MinimumSafePercent, 100);
        int stage = RustNativeCore.TryLianLiSetFanSpeed(channel, percent, out uint detailA, out uint detailB);
        if (stage == 1) return;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        WithControllerRetry(handle => WriteFanSpeed(handle, channel, percent));
    }

    public static void SetAllFanRpm(int rpm)
    {
        rpm = Math.Clamp(rpm, MinimumSafeRpm, MaximumRpm);
        int percent = RpmToPercent(rpm);
        SetAllFanSpeed(Math.Clamp(percent, MinimumSafePercent, 100));
    }

    public static void SetFanRpm(int channel, int rpm)
    {
        SetFanRpm(channel, rpm, MaximumRpm);
    }

    public static void SetFanRpm(int channel, int rpm, int calibratedMaxRpm)
    {
        ValidateFanChannel(channel);
        calibratedMaxRpm = Math.Clamp(calibratedMaxRpm, 1200, 2600);
        rpm = Math.Clamp(rpm, MinimumSafeRpm, calibratedMaxRpm);
        int percent = (int)Math.Round((rpm - MinimumRpm) * 100d / Math.Max(1, calibratedMaxRpm - MinimumRpm));
        SetFanSpeed(channel, Math.Clamp(percent, MinimumSafePercent, 100));
    }

    public static int RpmToPercent(int rpm) =>
        Math.Clamp((int)Math.Round((Math.Clamp(rpm, MinimumRpm, MaximumRpm) - MinimumRpm) * 100d /
                                  (MaximumRpm - MinimumRpm)), 0, 100);

    public static void SetAllMotherboardPwm()
    {
        int stage = RustNativeCore.TryLianLiSetAllMotherboardPwm(out uint detailA, out uint detailB);
        if (stage == 1) return;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        WithControllerRetry(handle =>
        {
            for (int channel = 0; channel < PhysicalFanChannels; channel++)
            {
                SendFeatureReport(handle, BuildFanModeReport(channel, motherboardPwm: true));
                System.Threading.Thread.Sleep(120);
            }
        });
    }

    public static void SetArgbSync(bool enabled)
    {
        int stage = RustNativeCore.TryLianLiSetArgbSync(enabled, out uint detailA, out uint detailB);
        if (stage == 1) return;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        WithControllerRetry(handle =>
        {
            byte[] report = new byte[65];
            report[0] = 0xE0;
            report[1] = 0x10;
            report[2] = 0x61;
            report[3] = enabled ? (byte)1 : (byte)0;
            SendFeatureReport(handle, report);
        });
    }

    public static void SetAllEffect(byte mode, byte speed, byte direction, byte red, byte green, byte blue, int brightnessPercent)
    {
        int stage = RustNativeCore.TryLianLiSetAllEffect(
            mode, speed, direction, red, green, blue, brightnessPercent, out uint detailA, out uint detailB);
        if (stage == 1) return;
        ThrowIfNativeHidFailed(stage, detailA, detailB);

        WithControllerRetry(handle =>
        {
            byte brightness = MapBrightness(brightnessPercent);
            for (int channel = 0; channel < RgbChannels; channel++)
                WriteRgbEffect(handle, channel, mode, speed, direction, red, green, blue, brightness);
            SendGlobalRgbCommit(handle);
        });
    }

    private static void ValidateFanChannel(int channel)
    {
        if (channel < 0 || channel >= PhysicalFanChannels)
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "Fan channel must be 0-3.");
    }

    private static void WriteFanSpeed(SafeFileHandle handle, int channel, int percent)
    {
        SendFeatureReport(handle, BuildFanModeReport(channel, motherboardPwm: false));
        System.Threading.Thread.Sleep(35);
        SendFeatureReport(handle, BuildFanSpeedReport(channel, percent));
        System.Threading.Thread.Sleep(70);
    }

    private static void WriteRgbEffect(SafeFileHandle handle, int rgbChannel, byte mode, byte speed, byte direction,
        byte red, byte green, byte blue, byte brightness, int fanCount = 4)
    {
        speed = NormalizeEffectSpeed(speed);
        SendFeatureReport(handle, BuildRgbStartReport(rgbChannel, fanCount));
        System.Threading.Thread.Sleep(15);
        WriteOutputReport(handle, BuildRgbColorReport(rgbChannel, red, green, blue, fanCount));
        System.Threading.Thread.Sleep(15);
        SendFeatureReport(handle, BuildRgbCommitReport(rgbChannel, mode, speed, direction, brightness));
        System.Threading.Thread.Sleep(15);
    }

    private static void SendGlobalRgbCommit(SafeFileHandle handle)
    {
        byte[] report = new byte[65];
        report[0] = 0xE0;
        report[1] = 0x60;
        report[2] = 0x00;
        report[3] = 0x01;
        SendFeatureReport(handle, report);
        System.Threading.Thread.Sleep(20);
    }

    private static void WithControllerRetry(Action<SafeFileHandle> action)
    {
        _ = WithControllerRetry(handle =>
        {
            action(handle);
            return true;
        });
    }

    private static T WithControllerRetry<T>(Func<SafeFileHandle, T> action)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using SafeFileHandle handle = OpenController();
                return action(handle);
            }
            catch (Exception ex)
            {
                last = ex;
                if (attempt < 2)
                    System.Threading.Thread.Sleep(120 + attempt * 180);
            }
        }

        throw new InvalidOperationException("Lian Li controller nereaguje ani po automatickém reconnectu.", last);
    }

    private static byte[] BuildFanModeReport(int channel, bool motherboardPwm)
    {
        byte[] report = new byte[65];
        report[0] = 0xE0;
        report[1] = 0x10;
        report[2] = 0x62;
        report[3] = (byte)((0x10 << channel) | (motherboardPwm ? (0x01 << channel) : 0));
        return report;
    }

    private static byte[] BuildFanSpeedReport(int channel, int percent)
    {
        byte[] report = new byte[65];
        report[0] = 0xE0;
        report[1] = (byte)(0x20 + channel);
        report[2] = 0x00;
        report[3] = percent == 0
            ? (byte)10
            : (byte)Math.Clamp((int)((250d + 17.5d * percent) / 20d), 0, 255);
        return report;
    }
    private static byte[] BuildRgbStartReport(int channel, int fanCount = 4)
    {
        byte[] report = new byte[65];
        report[0] = 0xE0;
        report[1] = 0x10;
        report[2] = 0x60;
        report[3] = (byte)(1 + channel / 2);
        report[4] = (byte)Math.Clamp(fanCount, 1, 4);
        return report;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const int ErrorNoMoreItems = 259;
    private static readonly IntPtr InvalidHandleValue = new(-1);


}
