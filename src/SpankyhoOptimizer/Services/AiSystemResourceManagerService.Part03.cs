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

    private static readonly string[] ServiceAllowlist =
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

    // Precompute immutable journal lookup keys once. The frequent fast pass
    // must not format dozens of service|name strings every few seconds.
    internal static readonly string[] ServiceAllowlistKeys =
        Array.ConvertAll(ServiceAllowlist, static name => "service|" + name);

    private static readonly HashSet<string> AutomaticServiceCandidates =
        new(ServiceAllowlist, StringComparer.OrdinalIgnoreCase);

    private static readonly string[] DriverAllowlist =
    {
        "Beep",
        "flpydisk",
        "sfloppy",
        "parport",
        "parvdm",
        "Changer",
        "sermouse",
        "Serial",
        "fdc",      // floppy disk controller: only demand-start/no Enum device
        "serenum"   // legacy serial enumerator: same strict driver gates
    };

    // Fast active driver checks never need to format durable journal keys.
    internal static readonly string[] DriverAllowlistKeys =
        Array.ConvertAll(DriverAllowlist, static name => "driver|" + name);

    private static readonly string[] TaskAllowlist =
    {
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
        @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
        @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
        @"\Microsoft\Windows\Feedback\Siuf\DmClient",
        @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
        @"\Microsoft\Windows\Maps\MapsToastTask",
        @"\Microsoft\Windows\Maps\MapsUpdateTask",
        @"\Microsoft\Windows\Application Experience\PcaPatchDbTask",
        @"\Microsoft\Windows\Application Experience\StartupAppTask",
        @"\Microsoft\Windows\Customer Experience Improvement Program\KernelCeipTask",
        @"\Microsoft\Windows\Customer Experience Improvement Program\BthSQM",
        @"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
        @"\Microsoft\Windows\PerformanceTrace\ShowFeedbackToast",
        // Optional legacy telemetry tasks: absent on many Windows 11 builds.
        // They retain the same live-state, A/B/A and scheduled-run safeguards.
        @"\Microsoft\Windows\Application Experience\AitAgent",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Uploader",
        // Legacy scheduled performance assessment; optional/absent on many builds.
        @"\Microsoft\Windows\Maintenance\WinSAT",
        // Optional telemetry/feedback, subject to existing live-state and rollback gates.
        @"\Microsoft\Windows\Customer Experience Improvement Program\HypervisorFlightingTask",
        @"\Microsoft\Windows\Application Experience\MareBackup",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Sqm-Tasks",
        // Optional telemetry, cosmetic sync and scheduled power diagnostics.
        // Still subject to live-state, upcoming-run, A/B/A and restore gates.
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
        @"\Microsoft\Windows\Shell\ThemesSyncedImageDownload",
        @"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem",
        @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReporting",
        @"\Microsoft\Windows\Flighting\FeatureConfig\BootstrapUsageDataReporting",
        @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataFlushing",
        @"\Microsoft\Windows\Flighting\FeatureConfig\UsageDataReceiver",
        // Optional usage-processing job. Do not include configuration
        // reconciliation, security safeguards or Windows Update tasks.
        @"\Microsoft\Windows\Flighting\FeatureConfig\GovernedFeatureUsageProcessing"
    };

    internal static readonly string[] TaskAllowlistKeys =
        Array.ConvertAll(TaskAllowlist, static path => "task|" + path);

    // Read-only summary uses these immutable admission identities; it must
    // never treat a missing journal row as proof of a missing OS component.
    private static readonly HashSet<string> AutomaticTaskCandidates =
        new(TaskAllowlist, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AutomaticDriverCandidates =
        new(DriverAllowlist, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> CriticalServiceDenylist = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs","DcomLaunch","RpcEptMapper","PlugPlay","Power","EventLog","Schedule",
        "Winmgmt","W32Time","Dhcp","Dnscache","NlaSvc","Netman","LanmanWorkstation",
        "LanmanServer","BFE","MpsSvc","WinDefend","WdNisSvc","SecurityHealthService",
        "CryptSvc","TrustedInstaller","wuauserv","UsoSvc","BITS","DoSvc","msiserver",
        "AudioSrv","AudioEndpointBuilder","MMCSS","StorSvc","stornvme","disk","partmgr",
        "USBHUB3","usbhub","HidServ","PawnIO"
    };

    private static readonly string[] CriticalServiceFragments =
    {
        "rpc","storage","stor","disk","nvme","usb","hid","network","defender",
        "security","firewall","update","installer","crypt","eventlog","audio"
    };

    private readonly Dictionary<string, AiSystemRuntimeItemState> _items =
        new(StringComparer.OrdinalIgnoreCase);
    private long _lastTickStamp; // monotonic maintenance cadence
    private string _lastAction = "none";
    private string _lastError = string.Empty;
    private int _restoredCount;
    private readonly AiSelfOptimizationService _selfOptimizer = new();
    // Learned local hour/day activity; only defers NEW optional trials.
    private readonly AiWorkloadForecastService _forecast = new();
    private readonly AiWindowsSearchOptimizationService _searchOptimization = new();
    private readonly AiUnusedBluetoothOptimizationService _bluetoothOptimization = new();
    private readonly AiUnusedLocationOptimizationService _locationOptimization = new();
    private readonly AiUnusedPnpDeviceOptimizationService _unusedPnpDevices = new();
    private readonly AiWindowsSearchMaintenanceTaskService _searchMaintenanceTask = new();
    private readonly AiOptionalTaskOptimizationService _optionalTasks = new();
    private readonly AiSystemInventoryCoverageService _fullInventory = new();
    private readonly AiThirdPartyIdleAutomationService _thirdPartyIdle = new();
    private readonly AiTweakRuntimeService _tweakRuntime = new();
    private readonly AiSecurityHardeningService _securityRuntime = new();
    private string _lastPersistJson = string.Empty;
    // Immutable record values from the last successful durable checkpoint.
    // Avoid repeat sorting/JSON allocations during unchanged 5s cycles.
    private AiSystemRuntimeItemState[]? _lastDurableJournalValues;
    private AiSystemHealthFingerprint? _lastHealthFingerprint;
    private DateTime _lastHealthWriteUtc = DateTime.MinValue;
    private long _lastCloudSyncStamp;
    private long _lastServiceDeepScanStamp;
    private DateTime _lastPerUserObservationPruneUtc = DateTime.MinValue;
    private long _lastTaskDeepScanStamp;
    private long _lastDriverDeepScanStamp;
    private double _lastServiceScanMs;
    private double _lastTaskScanMs;
    private double _lastDriverScanMs;
    private readonly Queue<AiBackgroundLoadSample> _quietLoadSamples = new();
    private DateTime? _quietEpochStartUtc;
    private bool _maintenanceMutationCommitted;
    private int _maintenanceKindCursor;
    private int _serviceCandidateCursor;
    private int _taskCandidateCursor;
    private int _driverCandidateCursor;
    private bool _recoverInterruptedTrials;
    private bool _maintenanceWriteFaulted;
    private bool _journalLoadHealthy = true;
    private bool _journalInitiallyAbsent;

    public AiSystemResourceManagerService()
    {
        AiProcessPriorityRetirement.DrainOnce();
        LoadItems();
        _recoverInterruptedTrials =
            AiPendingTrialSelectionPolicy.HasInterruptedOrPendingJournal(_items.Values);
    }
}
