using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private static string[] CreateServiceAllowlist()
    {
        return new[]
        {
        "DiagTrack",
        "MapsBroker",
        "Fax",
        "RetailDemo",
        "RemoteRegistry",
        "WMPNetworkSvc",
        "diagnosticshub.standardcollector.service",
        "AJRouter",
        "Wecsvc",
        "WalletService",
        "WerSvc",
        "TrkWks",
        "wisvc",
        "dmwappushservice",
        "PhoneSvc",
        "SEMgrSvc",
        "SharedRealitySvc",
        "DPS",
        "WdiSystemHost",
        "WdiServiceHost",
        // Optional legacy monitoring and application support, measured A/B/A only.
        "ADPSvc",
        "InventorySvc",
        "GraphicsPerfSvc",
        "SNMPTrap",
        "SmsRouter",
        "AxInstSV",
        "pla",
        // Additional optional Windows user-facing features. These may be
        // experimented on ONLY during independently proven quiet windows;
        // live stop/dependency/readback, A/B/A and rollback still gate writes.
        "EntAppSvc",           // enterprise app management (if installed)
        // lfsvc has dedicated privacy-consent ownership and restoration.
        // Never A/B/A-disable it through the generic service candidate pool.
        "SensorDataService",   // optional sensor data service
        "SensorService",       // optional sensor access service
        "SensrSvc"             // optional sensor monitoring
        };
    }
}

