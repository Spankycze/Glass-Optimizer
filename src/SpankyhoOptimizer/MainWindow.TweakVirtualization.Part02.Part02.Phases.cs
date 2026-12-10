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

    private async Task RunToggleStateBodyPhaseAsync(TweakDefinition source, TweakVirtualRowViewModel vm, Border card, bool originalPending, bool[] attachedHolder)
    {
            source.Pending = !originalPending;
            vm.Refresh(_tweakViewMode, force: true);
            if (vm.Pending != source.Pending)
                throw new InvalidOperationException("Virtual toggle neodpovídá source.Pending po force-refreshi.");

            var grid = card.Child as Grid ?? throw new InvalidOperationException("Classic tweak card nemá Grid.");
            var cardRefs = grid.Tag as ClassicTweakCardRefs
                ?? throw new InvalidOperationException("Classic tweak card nemá přímé odkazy.");
            var toggle = cardRefs.Toggle;
            int writebacksBeforeSync = cardRefs.UserWritebacks;
            RefreshClassicTweakCard(card);
            // Explicitly simulate unrelated queued dirty-state work. This
            // previously caused a false failure when the smoke reset/read the
            // shared flag even though the tested card never wrote back.
            QueueDirtyStateRefresh();
            await Task.Yield();
            // The shared _dirtyRefreshQueued can be set by any concurrent
            // background tweak detection. Only this card's writeback count
            // proves whether the programmatic toggle refresh changed a model.
            if (cardRefs.UserWritebacks != writebacksBeforeSync)
                throw new InvalidOperationException("Programová synchronizace classic toggle nečekaně změnila Pending.");
            if (toggle.IsOn != source.Pending)
                throw new InvalidOperationException("Classic toggle neodpovídá source.Pending po force-refreshi.");

            card.Opacity = 0;
            ContentStack.Children.Add(card);
            attachedHolder[0] = true;
            card.UpdateLayout();
            toggle.ApplyTemplate();
            await Task.Yield();

            // Test the actual ToggleSwitch -> Toggled -> tweak Pending path, not just visual states.
            bool start = toggle.IsOn;
            int writesBeforeUserToggle = cardRefs.UserWritebacks;
            toggle.IsOn = !start;
            await Task.Yield();
            if (source.Pending != toggle.IsOn ||
                cardRefs.UserWritebacks != writesBeforeUserToggle + 1)
                throw new InvalidOperationException("ToggleSwitch Toggled handler nepropagoval přesně jednu změnu Pending.");

            toggle.IsOn = start;
            await Task.Yield();
            if (source.Pending != start ||
                cardRefs.UserWritebacks != writesBeforeUserToggle + 2)
                throw new InvalidOperationException("ToggleSwitch návrat stavu nepropagoval přesně jednu změnu Pending.");

            if (!toggle.IsEnabled)
                throw new InvalidOperationException("Editovatelný tweak má neaktivní ToggleSwitch.");
    }
}

