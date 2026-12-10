using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private TweakVirtualRowViewModel[]? _virtualTweakRows;
    private Dictionary<TweakDefinition, TweakVirtualRowViewModel>? _virtualTweakRowMapStore;
    private Dictionary<string, DeferredVirtualState>? _deferredVirtualStatesStore;
    private Dictionary<string, VirtualDashboardMetricRefs>? _virtualDashboardMetricRefsStore;

    private sealed record VirtualDashboardMetricRefs(
        TextBlock ReadBackValue,
        TextBlock ReadBackDetail,
        TextBlock ActiveValue,
        TextBlock ActiveDetail);

    private Dictionary<string, VirtualDashboardMetricRefs> VirtualDashboardMetricRefsBySection =>
        _virtualDashboardMetricRefsStore ??= new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<TweakDefinition, TweakVirtualRowViewModel> _virtualTweakRowMap
    {
        get => _virtualTweakRowMapStore ??= new();
        set => _virtualTweakRowMapStore = value;
    }

    private Dictionary<string, DeferredVirtualState> _deferredVirtualStates =>
        _deferredVirtualStatesStore ??= new(StringComparer.OrdinalIgnoreCase)
        {
            ["system"] = new DeferredVirtualState(),
            ["privacy"] = new DeferredVirtualState(),
            ["ui"] = new DeferredVirtualState(),
            ["update"] = new DeferredVirtualState()
        };

    private sealed record DeferredVirtualGroup(Panel Target, string Title, List<TweakVirtualRowViewModel> Rows);
    private sealed class DeferredVirtualState
    {
        public Queue<DeferredVirtualGroup> Groups { get; } = new();
        public DataTemplate? RowTemplate { get; set; }
        public int Generation { get; set; }
        public bool BatchQueued { get; set; }
    }

    private bool UseVirtualTweakRows() => _section is "system" or "privacy" or "update" || _tweaks.Count >= 24;

    private void ClearVirtualTweakRows()
    {
        bool hasRows = _virtualTweakRows is { Length: > 0 } || (_virtualTweakRowMapStore?.Count ?? 0) > 0;
        bool hasDeferred = false;
        if (_deferredVirtualStatesStore != null)
        {
            foreach (var state in _deferredVirtualStatesStore.Values)
            {
                if (state.BatchQueued || state.RowTemplate != null || state.Groups.Count > 0)
                {
                    hasDeferred = true;
                    break;
                }
            }
        }
        if (!hasRows && !hasDeferred) return;

        _virtualTweakRows = null;
        // Do not clear the map in-place: page caches (Privacy/System/etc.) can own the
        // same dictionary instance and must retain their tweak->row mapping across
        // navigation. Detach this page instead; the next virtual page gets its own map.
        _virtualTweakRowMap = new Dictionary<TweakDefinition, TweakVirtualRowViewModel>();

        // Deferred groups retain their target Panel and row VMs. When navigation leaves
        // a virtualized section, release those references immediately instead of waiting
        // for queued dispatcher callbacks that will no-op on the new section.
        if (_deferredVirtualStatesStore != null)
        {
            foreach (var state in _deferredVirtualStatesStore.Values)
            {
                state.Generation++;
                state.BatchQueued = false;
                state.Groups.Clear();
                state.RowTemplate = null;
            }
        }
    }

    private static int ImmediateVirtualGroupCount(string section) => section switch
    {
        // Keep the first two System groups visible as soon as the deferred
        // page root appears. The remaining groups still build in short idle
        // slices; cold foreground navigation and its 35ms gate stay intact.
        "system" => 2,
        "privacy" => 0,
        "ui" => 0,
        "update" => 0,
        _ => int.MaxValue
    };

    private void BuildVirtualTweakCards(Panel? rootHost = null)
    {
        var (perf, section, deferredState, rowTemplate, sectionIconSource, groups, allRows, immediateGroups, virtualAttachTarget) = BuildVirtualTweakCardsSetupPhase(rootHost);
        virtualAttachTarget = BuildVirtualDashboardPhase(section, perf, virtualAttachTarget, virtualAttachTarget);
        BuildVirtualGroupsLoopPhase(perf, groups, deferredState, immediateGroups, virtualAttachTarget, rowTemplate, sectionIconSource, allRows);
        long finalizeMs = 0, scheduleMs = 0;
        long finalizeStartMs = perf.ElapsedMilliseconds;
        _virtualTweakRows = allRows.ToArray();
        int deferredCount = deferredState?.Groups.Count ?? 0;
        finalizeMs = perf.ElapsedMilliseconds - finalizeStartMs;

        long scheduleStartMs = perf.ElapsedMilliseconds;
        if (deferredCount > 0) ScheduleDeferredVirtualGroups(section);
        scheduleMs = perf.ElapsedMilliseconds - scheduleStartMs;

    }


}
