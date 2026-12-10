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

    private (System.Diagnostics.Stopwatch Perf, string Section, DeferredVirtualState? DeferredState, DataTemplate RowTemplate, ImageSource SectionIconSource, List<(string Key, List<TweakDefinition> Tweaks)> Groups, List<TweakVirtualRowViewModel> AllRows, int ImmediateGroups, Panel VirtualAttachTarget) BuildVirtualTweakCardsSetupPhase(Panel? rootHost)
    {
        var perf = Stopwatch.StartNew();
        ClearVirtualTweakRows();
        long clearRowsMs = perf.ElapsedMilliseconds;
        string section = _section;
        _deferredVirtualStates.TryGetValue(section, out var deferredState);
        if (deferredState != null) ClearDeferredVirtualGroups(section);
        long deferredClearMs = perf.ElapsedMilliseconds - clearRowsMs;

        var rowTemplate = UiResourceService.Get<DataTemplate>("TweakVirtualRowTemplate");
        long resourceMs = perf.ElapsedMilliseconds - clearRowsMs - deferredClearMs;
        long iconStartMs = perf.ElapsedMilliseconds;
        ImageSource sectionIconSource = SectionIconSource(section);
        long iconMs = perf.ElapsedMilliseconds - iconStartMs;
        IEnumerable<TweakDefinition> groupSource = section == "system" && _darkTheme
            ? _tweaks.OrderBy(GlassSystemOrder)
            : _tweaks;
        var groups = new List<(string Key, List<TweakDefinition> Tweaks)>();
        var groupIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in groupSource)
        {
            string key = section == "system" && _darkTheme ? GlassSystemGroup(tweak) : tweak.Group;
            if (!groupIndexes.TryGetValue(key, out int index))
            {
                index = groups.Count;
                groupIndexes[key] = index;
                groups.Add((key, new List<TweakDefinition>()));
            }
            groups[index].Tweaks.Add(tweak);
        }
        long groupMs = perf.ElapsedMilliseconds - clearRowsMs - deferredClearMs - resourceMs - iconMs;
        long setupMs = perf.ElapsedMilliseconds;
        var allRows = new List<TweakVirtualRowViewModel>(_tweaks.Count);
        int immediateGroups = ImmediateVirtualGroupCount(section);
        Panel rootAttachTarget = rootHost ?? ContentStack;
        Panel virtualAttachTarget = rootAttachTarget;
        return (perf, section, deferredState, rowTemplate, sectionIconSource, groups, allRows, immediateGroups, virtualAttachTarget);
    }

    private Panel BuildVirtualDashboardPhase(string section, System.Diagnostics.Stopwatch perf, Panel virtualAttachTarget, Panel rootAttachTarget)
    {
        long dashboardMs = 0, virtualRootAttachMs = 0;
        if (section is "privacy" or "system")
        {
            var virtualRoot = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };

            long phase = perf.ElapsedMilliseconds;
            virtualRoot.Children.Add(BuildVirtualSectionDashboard(section));
            dashboardMs = perf.ElapsedMilliseconds - phase;

            phase = perf.ElapsedMilliseconds;
            rootAttachTarget.Children.Add(virtualRoot);
            virtualRootAttachMs = perf.ElapsedMilliseconds - phase;
            virtualAttachTarget = virtualRoot;
            if (_darkTheme)
            {
                var glassGroups = CreateGlassGroupGrid();
                virtualRoot.Children.Add(glassGroups);
                virtualAttachTarget = glassGroups;
            }
        }
        return virtualAttachTarget;
    }

    private void BuildVirtualGroupsLoopPhase(System.Diagnostics.Stopwatch perf, List<(string Key, List<TweakDefinition> Tweaks)> groups, DeferredVirtualState? deferredState, int immediateGroups, Panel virtualAttachTarget, DataTemplate rowTemplate, ImageSource sectionIconSource, List<TweakVirtualRowViewModel> allRows)
    {
        long headerMs = 0, vmMs = 0, repeaterMs = 0, expanderMs = 0, attachMs = 0;
        int groupIndex = 0;
        foreach (var group in groups)
        {
            string groupTitle = group.Key;
            bool deferred = deferredState != null && groupIndex >= immediateGroups;

            long phase = perf.ElapsedMilliseconds;
            var rows = new List<TweakVirtualRowViewModel>(group.Tweaks.Count);
            foreach (var tweak in group.Tweaks)
            {
                tweak.PropertyChanged -= Tweak_PropertyChanged;
                tweak.PropertyChanged += Tweak_PropertyChanged;
                var vm = new TweakVirtualRowViewModel(tweak, _tweakViewMode, _ => QueueDirtyStateRefresh(), sectionIconSource, deferInitialRefresh: deferred);
                rows.Add(vm); allRows.Add(vm); _virtualTweakRowMap[tweak] = vm;
            }
            vmMs += perf.ElapsedMilliseconds - phase;

            if (deferred && deferredState != null)
            {
                deferredState.Groups.Enqueue(new DeferredVirtualGroup(virtualAttachTarget, groupTitle, rows));
                deferredState.RowTemplate = rowTemplate;
                groupIndex++;
                continue;
            }

            phase = perf.ElapsedMilliseconds;
            var header = CreateVirtualGroupHeader(groupTitle);
            headerMs += perf.ElapsedMilliseconds - phase;

            phase = perf.ElapsedMilliseconds;
            var groupContent = CreateVirtualGroupRepeater(rows, rowTemplate);
            repeaterMs += perf.ElapsedMilliseconds - phase;

            phase = perf.ElapsedMilliseconds;
            var expander = CreateVirtualGroupExpander(header, groupContent, expanded: true);
            expanderMs += perf.ElapsedMilliseconds - phase;

            phase = perf.ElapsedMilliseconds;
            AttachVirtualGroup(virtualAttachTarget, expander);
            attachMs += perf.ElapsedMilliseconds - phase;
            groupIndex++;
        }
    }
}

