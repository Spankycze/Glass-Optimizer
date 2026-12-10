using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private bool RunFeatureProfileMigrationSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", UserFeatureProfileService.RunMigrationSafetySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "FEATURE_PROFILE_MIGRATION_SMOKE_FAIL", ex);
                Environment.Exit(116);
            }
            return true;
    }

    private bool RunJsonQuarantinePreservationSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", SelfHealingJsonService.RunQuarantinePreservationSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "JSON_QUARANTINE_PRESERVATION_SMOKE_FAIL", ex);
                Environment.Exit(115);
            }
            return true;
    }

    private async Task<bool> RunStorageTemperatureGenerationSmokeAsync2(string[] cli)
    {
            try
            {
                LogService.Info("regression", await NativeSystemProbeService.RunStorageTemperatureGenerationSmokeAsync());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "STORAGE_TEMPERATURE_GENERATION_SMOKE_FAIL", ex);
                Environment.Exit(114);
            }
            return true;
    }

    private bool RunCommunityCursorAtomicSmoke2(string[] cli)
    {
            try
            {
                LogService.Info("regression", CursorCommunityPackService.RunCommunityCursorAtomicSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "COMMUNITY_CURSOR_ATOMIC_SMOKE_FAIL", ex);
                Environment.Exit(113);
            }
            return true;
    }
}

