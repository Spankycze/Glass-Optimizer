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
public static class LianLiSlInfinityService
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

    private static int[] ReadFanRpmsCore(SafeFileHandle handle)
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

    private static void ThrowIfNativeHidFailed(int stage, uint detailA, uint detailB)
    {
        if (stage >= 2)
            throw new InvalidOperationException(
                "Lian Li controller nereaguje ani po automatickém reconnectu.",
                CreateNativeHidFailure(stage, detailA, detailB));
    }

    private static Exception CreateNativeHidFailure(int stage, uint detailA, uint detailB) => stage switch
    {
        2 => new InvalidOperationException("Lian Li SL-Infinity controller 0CF2:A102 nebyl nalezen."),
        3 => new Win32Exception(unchecked((int)detailA), "Nelze otevřít Lian Li HID controller."),
        4 => new InvalidOperationException("Lian Li HID rozhraní nemá Input Report."),
        5 => new InvalidOperationException("Lian Li HID rozhraní nemá Output Report."),
        6 => new InvalidOperationException("Lian Li HID rozhraní nemá Feature Report."),
        7 => new InvalidOperationException($"Lian Li Output Report je moc dlouhý ({detailA}>{detailB})."),
        8 => new Win32Exception(
            unchecked((int)detailA),
            $"Lian Li Output Report selhal ({detailB >> 16}/{detailB & 0xFFFF}, win32={unchecked((int)detailA)})."),
        9 => new Win32Exception(unchecked((int)detailA), $"Lian Li Feature Report selhal ({detailB} B)."),
        10 => new Win32Exception(unchecked((int)detailA), "Lian Li RPM Input Report selhal."),
        11 => new InvalidOperationException($"Lian Li RPM report je krátký ({detailA} B)."),
        _ => new InvalidOperationException(
            $"Lian Li RPM report obsahuje neplatnou hodnotu {detailA} na kanálu {detailB}."),
    };

    // Rebuilds, from the native stage code, the exact exception the managed
    // transaction would have thrown for the same driver refusal.
    private static Exception CreateFanReadFailure(int stage, uint detailA, uint detailB) => stage switch
    {
        2 => new InvalidOperationException("Lian Li HID rozhraní nemá Input Report."),
        3 => new InvalidOperationException("Lian Li HID rozhraní nemá Feature Report."),
        4 => new Win32Exception(unchecked((int)detailA), $"Lian Li Feature Report selhal ({detailB} B)."),
        5 => new Win32Exception(unchecked((int)detailA), "Lian Li RPM Input Report selhal."),
        6 => new InvalidOperationException($"Lian Li RPM report je krátký ({detailA} B)."),
        _ => new InvalidOperationException(
            $"Lian Li RPM report obsahuje neplatnou hodnotu {detailA} na kanálu {detailB}."),
    };

    private static bool TryGetCaps(SafeFileHandle handle, out HidCaps caps)
    {
        caps = default;
        if (!HidD_GetPreparsedData(handle, out IntPtr preparsed) || preparsed == IntPtr.Zero)
            return false;
        try
        {
            return HidP_GetCaps(preparsed, out caps) >= 0;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }
    // Interface enumeration is a pure read, so a trusted native answer is
    // final: an empty one means the scan saw no matching controller and only
    // an untrusted one falls back to the managed enumeration below.
    private static string? FindControllerPath()
    {
        string? native = RustNativeCore.TryFindHidControllerPath(VendorId, ProductId);
        if (native != null) return native.Length == 0 ? null : native;
        return FindControllerPathManaged();
    }

    private static string? FindControllerPathManaged()
    {
        HidD_GetHidGuid(out Guid hidGuid);
        IntPtr info = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        // SetupDiGetClassDevs is documented to fail with either INVALID_HANDLE_VALUE
        // or NULL, and a NULL device-info set must never reach the enumerator.
        if (info == InvalidHandleValue || info == IntPtr.Zero) return null;

        try
        {
            for (uint index = 0; ; index++)
            {
                var iface = new SpDeviceInterfaceData { cbSize = Marshal.SizeOf<SpDeviceInterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref hidGuid, index, ref iface))
                {
                    break;
                }

                SetupDiGetDeviceInterfaceDetail(info, ref iface, IntPtr.Zero, 0, out uint required, IntPtr.Zero);
                uint detailHeaderSize = (uint)(IntPtr.Size == 8 ? 8 : 6);
                if (required < detailHeaderSize || required > 65536) continue;
                IntPtr detail = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(info, ref iface, detail, required, out _, IntPtr.Zero))
                        continue;

                    string? devicePath = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (string.IsNullOrWhiteSpace(devicePath)) continue;

                    using SafeFileHandle handle = CreateFile(devicePath, 0, FileShareRead | FileShareWrite,
                        IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    if (handle.IsInvalid) continue;
                    var attr = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
                    if (!HidD_GetAttributes(handle, ref attr)) continue;
                    if (attr.VendorID != VendorId || attr.ProductID != ProductId) continue;
                    if (!TryGetCaps(handle, out HidCaps caps)) continue;
                    if (caps.FeatureReportByteLength > 0 && caps.InputReportByteLength > 0 && caps.OutputReportByteLength > 0)
                        return devicePath;
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(info); }
        return null;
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
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HidAttributes attributes);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool HidD_GetInputReport(SafeFileHandle hidDeviceObject, byte[] reportBuffer, int reportBufferLength);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidCaps capabilities);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData,
        ref Guid interfaceClassGuid, uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet,
        ref SpDeviceInterfaceData deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int bytesToWrite,
        out int bytesWritten, IntPtr overlapped);
}
