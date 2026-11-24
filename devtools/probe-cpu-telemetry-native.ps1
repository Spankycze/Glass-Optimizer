param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 5000,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$reducerPath = Join-Path $root 'src\SpankyhoOptimizer\Services\CpuTelemetrySelectionReducer.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.CpuTelemetry.cs'
$source = @'
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32.SafeHandles;

namespace LibreHardwareMonitor.Hardware
{
    public enum SensorType { Temperature, Load, Clock, Power }
}

namespace SpankyhoOptimizer.Services
{
    public static class CpuTemperatureService
    {
        public sealed record CpuTelemetrySample(
            double? Celsius,
            string TemperatureSensor,
            string CpuName,
            double? LoadPercent,
            double? EffectiveClockMHz,
            double? PackagePowerW,
            double? MotherboardTempC = null,
            string? MotherboardSensor = null);

        internal static bool ContainsAny(string value, string a, string b) =>
            value.Contains(a, StringComparison.OrdinalIgnoreCase) ||
            value.Contains(b, StringComparison.OrdinalIgnoreCase);

        internal static bool ContainsAny(string value, string a, string b, string c) =>
            ContainsAny(value, a, b) ||
            value.Contains(c, StringComparison.OrdinalIgnoreCase);

        internal static bool ContainsAny(string value, string a, string b, string c, string d) =>
            ContainsAny(value, a, b, c) ||
            value.Contains(d, StringComparison.OrdinalIgnoreCase);
    }

    public static partial class RustNativeCore
    {
        private const string DllName = @"__NATIVE_PATH__";
        private static bool _available = true;
        internal static bool ForceManaged;
        internal static bool IsAvailable => !ForceManaged && _available;
        internal static uint Version => spanky_native_version();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern uint spanky_native_version();
    }
}
'@

$source = $source.Replace('__NATIVE_PATH__', $NativePath.Replace('"', '""'))
foreach ($path in @($nativeFacadePath, $reducerPath))
{
    $body = Get-Content -LiteralPath $path -Raw
    $body = [regex]::Replace($body, '(?m)^using [^\r\n]+;\r?\n', '')
    $body = $body.Replace('namespace SpankyhoOptimizer.Services;', '')
    $source += "`nnamespace SpankyhoOptimizer.Services`n{`n" + $body + "`n}`n"
}

$source += @'

namespace SpankyhoOptimizer.Services
{
    public sealed class CpuTelemetryRow
    {
        internal readonly int Kind;
        internal readonly float Value;
        internal readonly uint Flags;
        internal readonly string Hardware;
        internal readonly string Sensor;

        internal CpuTelemetryRow(int kind, float value, uint flags, string hardware, string sensor)
        {
            Kind = kind;
            Value = value;
            Flags = flags;
            Hardware = hardware;
            Sensor = sensor;
        }
    }

    public static class CpuTelemetryProbe
    {
        private static readonly string[] HardwareNames =
        {
            "AMD Ryzen 7 7800X3D", "Intel Core i7-14700K", "cpu", "Motherboard",
            "Gigabyte B650 AORUS", "NVIDIA GeForce RTX 4070", "AMD Radeon RX 7800 XT",
            "Generic Controller", "", "CPU\0Package", "\uD800Hardware", "\uDC00Core",
            "Ryzen\u0131CPU", "CPU\u017Fensor"
        };

        private static readonly string[] SensorNames =
        {
            "CPU Package", "cpu package", "Tctl/Tdie", "Tdie", "Core (Tctl/Tdie)",
            "CPU Core #1", "CCD1", "System", "Motherboard", "Ambient", "T_Sensor",
            "Chipset", "PCH", "VRM", "CPU Total", "Total", "Package", "PPT",
            "CPU Cores", "Effective Clock", "Core #1 Clock", "GPU Core", "GPU Hot Spot",
            "", "Core\0Package", "\uD800Tdie", "\uDC00CPU", "Tdie\u0131", "CPU\u017F"
        };

        private static readonly float[] Values =
        {
            float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.0f, 0.0f,
            4.9999995f, 5.0f, 5.000001f, 39.5f, 40.0f, 64.5f, 65.0f, 99.5f,
            100.0f, 100.00001f, 124.99999f, 125.0f, 125.00001f, 149.99999f,
            150.0f, 150.00001f, 999.99994f, 1000.0f, 9999.9995f, 10000.0f
        };

        public static uint Abi()
        {
            if (Marshal.SizeOf<RustNativeCore.CpuTelemetrySnapshot>() != 104)
                throw new InvalidOperationException("CPU telemetry snapshot layout mismatch.");
            return RustNativeCore.Version;
        }

        public static CpuTemperatureService.CpuTelemetrySample Run(
            IReadOnlyList<CpuTelemetryRow> rows, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            using var reducer = new CpuTelemetrySelectionReducer();
            foreach (CpuTelemetryRow row in rows)
            {
                SensorType kind = row.Kind switch
                {
                    0 => SensorType.Temperature,
                    1 => SensorType.Load,
                    2 => SensorType.Clock,
                    _ => SensorType.Power
                };
                reducer.Add(row.Hardware, row.Sensor, kind, row.Value,
                    (row.Flags & 1) != 0, (row.Flags & 2) != 0,
                    (row.Flags & 4) != 0, (row.Flags & 8) != 0);
            }
            return reducer.Build();
        }

        public static string Verify(int scenarios, int rounds)
        {
            if (scenarios < 1 || rounds < 1)
                throw new ArgumentOutOfRangeException(nameof(scenarios));
            int diffs = 0;
            long comparedAdds = 0;
            Random random = new(170109);
            for (int scenario = 0; scenario < scenarios; scenario++)
            {
                var rows = new CpuTelemetryRow[64];
                for (int i = 0; i < rows.Length; i++)
                {
                    int kind = random.Next(4);
                    string hardware = HardwareNames[random.Next(HardwareNames.Length)];
                    string sensor = SensorNames[random.Next(SensorNames.Length)];
                    if ((scenario + i) % 3 == 0)
                        sensor = sensor.ToUpperInvariant();
                    float value = Values[random.Next(Values.Length)];
                    if (random.Next(5) == 0)
                        value = (float)(random.NextDouble() * 11000.0 - 500.0);
                    uint flags = (uint)random.Next(16);
                    rows[i] = new CpuTelemetryRow(kind, value, flags, hardware, sensor);
                }
                rows[0] = new CpuTelemetryRow(0, 64.5f, 2, "AMD Ryzen 7 7800X3D", "Tctl/Tdie");
                rows[1] = new CpuTelemetryRow(1, 37.25f, 2, "AMD Ryzen 7 7800X3D", "CPU Total");
                rows[2] = new CpuTelemetryRow(2, 4550.5f, 2, "AMD Ryzen 7 7800X3D", "Effective Clock");
                rows[3] = new CpuTelemetryRow(3, 82.25f, 2, "AMD Ryzen 7 7800X3D", "Package");
                rows[4] = new CpuTelemetryRow(0, 41.5f, 4 | 8, "Motherboard", "System");
                int mode = scenario % 97;
                if (mode < 4)
                {
                    for (int i = 0; i < rows.Length; i++)
                    {
                        if (rows[i].Kind == 0)
                            rows[i] = new CpuTelemetryRow(0, float.NaN, rows[i].Flags | 1,
                                rows[i].Hardware, rows[i].Sensor);
                    }
                    if (mode == 1)
                        rows[0] = new CpuTelemetryRow(0, 60.0f, 2, "", "");
                    else if (mode == 2)
                        rows[0] = new CpuTelemetryRow(0, 60.0f, 2, "CPU\0Package", "Core\0Package");
                    else if (mode == 3)
                        rows[0] = new CpuTelemetryRow(0, 60.0f, 2, "\uD800Hardware", "\uD800Tdie");
                }
                CpuTemperatureService.CpuTelemetrySample managed = Run(rows, false);
                CpuTemperatureService.CpuTelemetrySample native = Run(rows, true);
                comparedAdds += rows.Length;
                string? difference = Compare(managed, native);
                if (difference is not null && diffs++ < 8)
                    Console.WriteLine($"CPU_TELEMETRY_DIFF scenario={scenario} field={difference} managedCelsius={Format(managed.Celsius)} nativeCelsius={Format(native.Celsius)} managedSensor={managed.TemperatureSensor} nativeSensor={native.TemperatureSensor}");
            }

            CpuTelemetryRow[] benchmarkRows = RealisticRows();
            Run(benchmarkRows, false);
            Run(benchmarkRows, true);
            var managedTimes = new List<double>();
            var nativeTimes = new List<double>();
            long managedBytes = 0;
            long nativeBytes = 0;
            long checksum = 0;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                if ((repeat & 1) == 0)
                {
                    (double managedMs, long managedAllocated) = Measure(benchmarkRows, rounds, false);
                    managedTimes.Add(managedMs);
                    managedBytes = managedAllocated;
                    (double nativeMs, long nativeAllocated) = Measure(benchmarkRows, rounds, true);
                    nativeTimes.Add(nativeMs);
                    nativeBytes = nativeAllocated;
                }
                else
                {
                    (double nativeMs, long nativeAllocated) = Measure(benchmarkRows, rounds, true);
                    nativeTimes.Add(nativeMs);
                    nativeBytes = nativeAllocated;
                    (double managedMs, long managedAllocated) = Measure(benchmarkRows, rounds, false);
                    managedTimes.Add(managedMs);
                    managedBytes = managedAllocated;
                }
                checksum += Run(benchmarkRows, true).GetHashCode();
            }
            managedTimes.Sort();
            nativeTimes.Sort();
            return $"scenarios={scenarios} addsPerPass={benchmarkRows.Length} addsCompared={comparedAdds} diffs={diffs} rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={checksum}";
        }

        private static (double Ms, long Bytes) Measure(
            IReadOnlyList<CpuTelemetryRow> rows, int rounds, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            long checksum = 0;
            for (int i = 0; i < rounds; i++)
            {
                using var reducer = new CpuTelemetrySelectionReducer();
                foreach (CpuTelemetryRow row in rows)
                {
                    SensorType kind = row.Kind switch
                    {
                        0 => SensorType.Temperature,
                        1 => SensorType.Load,
                        2 => SensorType.Clock,
                        _ => SensorType.Power
                    };
                    reducer.Add(row.Hardware, row.Sensor, kind, row.Value,
                        (row.Flags & 1) != 0, (row.Flags & 2) != 0,
                        (row.Flags & 4) != 0, (row.Flags & 8) != 0);
                }
                checksum += reducer.Build().GetHashCode();
            }
            sw.Stop();
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        private static CpuTelemetryRow[] RealisticRows()
        {
            var rows = new List<CpuTelemetryRow>();
            foreach (string sensor in new[] { "CPU Package", "Tctl/Tdie", "Core (Tctl/Tdie)", "CCD1" })
                rows.Add(new(0, 55.0f + rows.Count, 2, "AMD Ryzen 7 7800X3D", sensor));
            foreach (string sensor in new[] { "CPU Total", "Package", "CPU Cores" })
                rows.Add(new(1, 20.0f + rows.Count, 2, "AMD Ryzen 7 7800X3D", sensor));
            for (int i = 0; i < 32; i++)
                rows.Add(new(2, 3600.0f + i * 37.5f, 2, "AMD Ryzen 7 7800X3D", $"Core #{i % 16} Clock"));
            foreach (string sensor in new[] { "Package", "PPT", "CPU Cores", "SoC" })
                rows.Add(new(3, 60.0f + rows.Count, 2, "AMD Ryzen 7 7800X3D", sensor));
            foreach (string sensor in new[] { "System", "Motherboard", "Ambient", "Chipset", "PCH", "VRM", "T_Sensor" })
                rows.Add(new(0, 35.0f + rows.Count, 4 | 8, "Gigabyte B650 AORUS", sensor));
            for (int i = 0; i < 20; i++)
                rows.Add(new(i % 4, 50.0f + i, 1, "NVIDIA GeForce RTX 4070", SensorNames[i]));
            for (int i = 0; i < 12; i++)
                rows.Add(new(i % 4, 30.0f + i, 0, "Generic Controller", SensorNames[i + 8]));
            return rows.ToArray();
        }

        private static string? Compare(
            CpuTemperatureService.CpuTelemetrySample managed,
            CpuTemperatureService.CpuTelemetrySample native)
        {
            if (!Same(managed.Celsius, native.Celsius)) return nameof(managed.Celsius);
            if (managed.TemperatureSensor != native.TemperatureSensor) return nameof(managed.TemperatureSensor);
            if (managed.CpuName != native.CpuName) return nameof(managed.CpuName);
            if (!Same(managed.LoadPercent, native.LoadPercent)) return nameof(managed.LoadPercent);
            if (!Same(managed.EffectiveClockMHz, native.EffectiveClockMHz)) return nameof(managed.EffectiveClockMHz);
            if (!Same(managed.PackagePowerW, native.PackagePowerW)) return nameof(managed.PackagePowerW);
            if (!Same(managed.MotherboardTempC, native.MotherboardTempC)) return nameof(managed.MotherboardTempC);
            if (managed.MotherboardSensor != native.MotherboardSensor) return nameof(managed.MotherboardSensor);
            return null;
        }

        private static bool Same(double? left, double? right) =>
            left.HasValue == right.HasValue &&
            (!left.HasValue || BitConverter.DoubleToInt64Bits(left.GetValueOrDefault()) == BitConverter.DoubleToInt64Bits(right.GetValueOrDefault()));

        private static string Format(double? value) =>
            value.HasValue ? value.Value.ToString("R") : "null";
    }
}
'@

$dllLiteral = [regex]::Match($source, 'private const string DllName = @"([^"]*)";')
if (-not $dllLiteral.Success -or $dllLiteral.Groups[1].Value -ne $NativePath) {
    throw "Native DLL literal does not match the requested path."
}
Add-Type -Language CSharp -TypeDefinition $source
$abi = [SpankyhoOptimizer.Services.CpuTelemetryProbe]::Abi()
if ($abi -lt 0x000D4500) { throw "Native ABI 0x$('{0:X8}' -f $abi) is below 0x000D4500." }
$result = [SpankyhoOptimizer.Services.CpuTelemetryProbe]::Verify($Scenarios, $Rounds)
if ($result -match 'diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"CPU_TELEMETRY_NATIVE_OK $result"
