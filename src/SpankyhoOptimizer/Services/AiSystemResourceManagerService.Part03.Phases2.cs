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

    private static string[] CreateTaskAllowlist()
    {
        return new[]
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
    }
}

