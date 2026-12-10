using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    private sealed class ApplyCoreState
    {
        internal IProgress<PowerProfileProgress>? Progress { get; init; }
        internal int ProgressStep { get; set; }
        internal AdaptivePowerProfile Adaptive { get; set; } = null!;
        internal string Vendor { get; set; } = string.Empty;
        internal string Cpu { get; set; } = string.Empty;
        internal bool Mobile { get; set; }
        internal int Epp { get; set; }
        internal int Boost { get; set; }
        internal string? OriginalGuid { get; set; }
        internal string? NewGuid { get; set; }
        internal bool CreatedNew { get; set; }
        internal bool GuardCommitted { get; set; }
        internal List<string> DuplicateGuids { get; set; } = new();
        internal List<(string Subgroup, string Setting, int Original)> RollbackValues { get; set; } = new();
    }

    private static ApplyCoreState CreateApplyCoreState(IProgress<PowerProfileProgress>? progress)
    {
        var state = new ApplyCoreState { Progress = progress };
        state.Adaptive = GetAdaptivePowerProfile();
        state.ProgressStep = 0;
        ApplyCoreReport(state, "Příprava", "Načítám aktivní power plán…", 1);
        state.Vendor = state.Adaptive.Vendor;
        state.Cpu = state.Adaptive.CpuName;
        state.Mobile = state.Adaptive.Mobile;
        state.Epp = state.Adaptive.Epp;
        state.Boost = state.Adaptive.Boost;
        state.OriginalGuid = null;
        state.NewGuid = null;
        state.CreatedNew = false;
        state.GuardCommitted = false;
        state.DuplicateGuids = new List<string>();
        state.RollbackValues = new List<(string Subgroup, string Setting, int Original)>();
        return state;
    }

    private static void ApplyCoreReport(ApplyCoreState state, string stage, string detail, int? percent = null)
    {
        const int totalSteps = 45;
        int pct = percent ?? Math.Clamp((int)Math.Round(state.ProgressStep * 100d / totalSteps), 0, 100);
        state.Progress?.Report(new PowerProfileProgress(state.ProgressStep, totalSteps, pct, stage, detail));
    }

    private static async Task<string> ApplyPerformanceCoreBodyAsync(ApplyCoreState state, CancellationToken ct)
    {
        var powerAliases = await ApplyPerformanceSettingsPhaseAsync(state, ct);
        return await ApplyPerformanceVerifyPhaseAsync(state, ct, powerAliases);
    }

}
