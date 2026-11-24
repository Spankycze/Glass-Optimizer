param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Scenarios = 4096,
    [int]$Rounds = 1200,
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$reducerPath = Join-Path $root 'src\SpankyhoOptimizer\Services\GpuTelemetrySelectionReducer.cs'
$nativeFacadePath = Join-Path $root 'src\SpankyhoOptimizer\Services\RustNativeCore.GpuTelemetry.cs'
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
    public enum SensorType { Temperature, Load }
}

namespace SpankyhoOptimizer.Services
{
    public static class CpuTemperatureService
    {
        public sealed record GpuTelemetrySample(
            double? Celsius,
            string TemperatureSensor,
            string GpuName,
            double? LoadPercent);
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
    public sealed class GpuTelemetryRow
    {
        internal readonly int Kind;
        internal readonly float Value;
        internal readonly string Hardware;
        internal readonly string Sensor;

        internal GpuTelemetryRow(int kind, float value, string hardware, string sensor)
        {
            Kind = kind;
            Value = value;
            Hardware = hardware;
            Sensor = sensor;
        }
    }

    public static class GpuTelemetryProbe
    {
        private static readonly string[] HardwareNames =
        {
            "NVIDIA GeForce RTX 3060 Ti", "AMD Radeon RX 7800 XT", "Intel Arc A770",
            "GPU", "", "GPU\0Core", "\uD800Hardware", "\uDC00Core", "Radeon\u0131GPU"
        };

        private static readonly string[] SensorNames =
        {
            "GPU Core", "gpu core", "Core", "GPU Hot Spot", "Hotspot", "Hot Spot",
            "GPU Memory", "D3D 3D", "D3D Copy", "GPU Power", "GPU Bus", "",
            "Core\0Package", "\uD800Core", "\uDC00Hotspot", "Hotspot\u0131", "Core\u017F"
        };

        private static readonly float[] Values =
        {
            float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.0f, 0.0f,
            4.9999995f, 5.0f, 5.000001f, 39.5f, 40.0f, 49.0f, 62.25f, 64.5f,
            99.5f, 100.0f, 100.00001f, 149.99999f, 150.0f, 150.00001f, 999.0f
        };

        public static uint Abi()
        {
            if (Marshal.SizeOf<RustNativeCore.GpuTelemetrySnapshot>() != 56)
                throw new InvalidOperationException("GPU telemetry snapshot layout mismatch.");
            return RustNativeCore.Version;
        }

        public static CpuTemperatureService.GpuTelemetrySample Run(
            IReadOnlyList<GpuTelemetryRow> rows, string? firstGpuName, bool native)
        {
            RustNativeCore.ForceManaged = !native;
            using var reducer = new GpuTelemetrySelectionReducer();
            foreach (GpuTelemetryRow row in rows)
            {
                SensorType kind = row.Kind == 0 ? SensorType.Temperature : SensorType.Load;
                reducer.Add(row.Hardware, row.Sensor, kind, row.Value);
            }
            return reducer.Build(firstGpuName);
        }

        public static string Verify(int scenarios, int rounds)
        {
            if (scenarios < 1 || rounds < 1)
                throw new ArgumentOutOfRangeException(nameof(scenarios));
            int diffs = 0;
            long comparedAdds = 0;
            Random random = new(170110);
            for (int scenario = 0; scenario < scenarios; scenario++)
            {
                var rows = new GpuTelemetryRow[32];
                for (int i = 0; i < rows.Length; i++)
                {
                    int kind = random.Next(2);
                    string hardware = HardwareNames[random.Next(HardwareNames.Length)];
                    string sensor = SensorNames[random.Next(SensorNames.Length)];
                    if ((scenario + i) % 3 == 0)
                        sensor = sensor.ToUpperInvariant();
                    float value = Values[random.Next(Values.Length)];
                    if (random.Next(5) == 0)
                        value = (float)(random.NextDouble() * 180.0 - 20.0);
                    rows[i] = new GpuTelemetryRow(kind, value, hardware, sensor);
                }
                rows[0] = new(0, 49.0f, "NVIDIA GeForce RTX 3060 Ti", "GPU Core");
                rows[1] = new(0, 62.3125f, "NVIDIA GeForce RTX 3060 Ti", "GPU Hot Spot");
                rows[2] = new(0, 71.25f, "NVIDIA GeForce RTX 3060 Ti", "GPU Memory");
                rows[3] = new(1, 24.0f, "NVIDIA GeForce RTX 3060 Ti", "GPU Core");
                rows[4] = new(1, 29.539251f, "NVIDIA GeForce RTX 3060 Ti", "GPU Memory");
                string? firstGpuName = "NVIDIA GeForce RTX 3060 Ti";
                int mode = scenario % 97;
                if (mode < 8)
                {
                    for (int i = 0; i < rows.Length; i++)
                    {
                        if (rows[i].Kind == 0)
                            rows[i] = new(0, float.NaN, rows[i].Hardware, rows[i].Sensor);
                    }
                    if (mode == 1)
                        firstGpuName = null;
                    else if (mode == 2)
                        firstGpuName = "";
                    else if (mode == 3)
                    {
                        rows[0] = new(0, 60.0f, "", "");
                        rows[3] = new(1, 25.0f, "", "");
                    }
                    else if (mode == 4)
                    {
                        rows[0] = new(0, 60.0f, "GPU\0Core", "Core\0Package");
                        rows[3] = new(1, 25.0f, "GPU\0Core", "D3D 3D\0Core");
                    }
                    else if (mode == 5)
                    {
                        rows[0] = new(0, 60.0f, "\uD800Hardware", "\uD800Core");
                        rows[3] = new(1, 25.0f, "\uD800Hardware", "\uD800D3D 3D");
                    }
                    else if (mode == 6)
                    {
                        rows[0] = new(0, 64.5f, "First", "GPU Core");
                        rows[1] = new(0, 64.5f, "Second", "GPU Core");
                        rows[3] = new(1, 50.0f, "First", "GPU Core");
                        rows[4] = new(1, 50.0f, "Second", "GPU Core");
                    }
                    else
                    {
                        rows[0] = new(0, 64.5f, "First", "gPu CoRe");
                        rows[3] = new(1, 50.0f, "First", "d3D 3d");
                    }
                }
                CpuTemperatureService.GpuTelemetrySample managed = Run(rows, firstGpuName, false);
                CpuTemperatureService.GpuTelemetrySample native = Run(rows, firstGpuName, true);
                comparedAdds += rows.Length;
                string? difference = Compare(managed, native);
                if (difference is not null && diffs++ < 8)
                    Console.WriteLine($"GPU_TELEMETRY_DIFF scenario={scenario} field={difference} managedCelsius={Format(managed.Celsius)} nativeCelsius={Format(native.Celsius)} managedSensor={managed.TemperatureSensor} nativeSensor={native.TemperatureSensor} managedGpu={managed.GpuName} nativeGpu={native.GpuName}");
            }

            GpuTelemetryRow[] benchmarkRows = RealisticRows();
            Run(benchmarkRows, benchmarkRows[0].Hardware, false);
            Run(benchmarkRows, benchmarkRows[0].Hardware, true);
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
                checksum += Run(benchmarkRows, benchmarkRows[0].Hardware, true).GetHashCode();
            }
            managedTimes.Sort();
            nativeTimes.Sort();
            return $"scenarios={scenarios} addsCompared={comparedAdds} diffs={diffs} rowsPerPass={benchmarkRows.Length} rounds={rounds} managedMs={managedTimes[2]:F3} nativeMs={nativeTimes[2]:F3} managedBytes={managedBytes} nativeBytes={nativeBytes} checksum={checksum}";
        }

        private static (double Ms, long Bytes) Measure(
            IReadOnlyList<GpuTelemetryRow> rows, int rounds, bool native)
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
                using var reducer = new GpuTelemetrySelectionReducer();
                foreach (GpuTelemetryRow row in rows)
                {
                    SensorType kind = row.Kind == 0 ? SensorType.Temperature : SensorType.Load;
                    reducer.Add(row.Hardware, row.Sensor, kind, row.Value);
                }
                checksum += reducer.Build(rows[0].Hardware).GetHashCode();
            }
            sw.Stop();
            GC.KeepAlive(checksum);
            return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        private static GpuTelemetryRow[] RealisticRows()
        {
            string hardware = "NVIDIA GeForce RTX 3060 Ti";
            return new[]
            {
                new GpuTelemetryRow(0, 49.0f, hardware, "GPU Core"),
                new GpuTelemetryRow(1, 24.0f, hardware, "GPU Core"),
                new GpuTelemetryRow(1, 8.0f, hardware, "GPU Memory Controller"),
                new GpuTelemetryRow(1, 13.0f, hardware, "GPU Video Engine"),
                new GpuTelemetryRow(1, 0.0f, hardware, "GPU Bus"),
                new GpuTelemetryRow(1, 18.167f, hardware, "GPU Power"),
                new GpuTelemetryRow(1, 24.065f, hardware, "GPU Board Power"),
                new GpuTelemetryRow(1, 6.0598464f, hardware, "D3D 3D"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Overlay"),
                new GpuTelemetryRow(1, 11.122762f, hardware, "D3D Video Decode"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.096675195f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Security"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Video Encode"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Optical Flow Accelerator 0"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D VR"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Security_1"),
                new GpuTelemetryRow(0, 62.3125f, hardware, "GPU Hot Spot"),
                new GpuTelemetryRow(1, 29.539251f, hardware, "GPU Memory"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Copy"),
                new GpuTelemetryRow(1, 0.0f, hardware, "D3D Security")
            };
        }

        private static string? Compare(
            CpuTemperatureService.GpuTelemetrySample managed,
            CpuTemperatureService.GpuTelemetrySample native)
        {
            if (!Same(managed.Celsius, native.Celsius)) return nameof(managed.Celsius);
            if (managed.TemperatureSensor != native.TemperatureSensor) return nameof(managed.TemperatureSensor);
            if (managed.GpuName != native.GpuName) return nameof(managed.GpuName);
            if (!Same(managed.LoadPercent, native.LoadPercent)) return nameof(managed.LoadPercent);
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
$abi = [SpankyhoOptimizer.Services.GpuTelemetryProbe]::Abi()
if ($abi -lt 0x000D4700) { throw "Native ABI 0x$('{0:X8}' -f $abi) is below 0x000D4700." }
$result = [SpankyhoOptimizer.Services.GpuTelemetryProbe]::Verify($Scenarios, $Rounds)
if ($result -match 'diffs=[1-9]') { throw $result }
if (-not $Quiet) { "Abi=0x$('{0:X8}' -f $abi)" }
"GPU_TELEMETRY_NATIVE_OK $result"
