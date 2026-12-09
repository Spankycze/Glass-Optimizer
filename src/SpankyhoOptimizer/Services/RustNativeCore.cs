// Loads `Spanky.NativeCore.dll` and holds the ABI markers the bridge gates on.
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
    private const uint RuntimePolicyAbi = 0x000D1900;
    private const uint FirewallAbi = 0x000D6800;
    private const uint TcpGlobalAbi = 0x000D6D00;
    private const uint ServiceStatusBatchAbi = 0x000D6900;
    private const uint ShellHandlerRowsAbi = 0x000D6A00;
    private const uint AutoServiceRowsAbi = 0x000D6B00;
    private const uint ServiceCatalogAbi = 0x000D6700;
    private const uint InstalledAppInventoryAbi = 0x000D7100;
    private const uint RegistryValuesAbi = 0x000D7500;
    private const uint LogTailAbi = 0x000D7600;
    private const uint JournalTailAbi = 0x000D7700;
    private const uint TrayIconsAbi = 0x000D7800;
    private const uint AudioEndpointsAbi = 0x000D7900;
    private const uint ContextMenuHandlersAbi = 0x000D7A00;
    private const uint PowerShellModulesAbi = 0x000D7B00;
    private const uint NetworkEchoAbi = 0x000D7C00;
    private const uint DnsUdpAbi = 0x000D7D00;
    private const uint CandidateTextAbi = 0x000D8000;
    private const uint CandidateQueryAbi = 0x000D8100;
    private const string DllName = "Spanky.NativeCore.dll";
    private static bool? _available;
    private static uint? _version;
    private static readonly SearchValues<char> SystemIdentitySeparators = SearchValues.Create("\0\r\n\t");
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();
    private const uint PerformanceAbi = 0x000D0C00;
    private const uint AiDecisionAbi = 0x000D0900;
    private const uint Batch3Abi = 0x000D0B00;
    private const uint FanCurveAbi = 0x000D4400;
    private const uint AiMaintenanceAbi = 0x000D0A00;
}
