using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void UnmountDialog(Grid overlay)
    {
        const string unmountKey = "SpankyDialogUnmounting";
        if (overlay.Resources.ContainsKey(unmountKey)) return;
        overlay.Resources[unmountKey] = true;
        overlay.IsHitTestVisible = false;

        Control? restore = null;
        if (_dialogFocusRestore.TryGetValue(overlay, out var weak))
        {
            _dialogFocusRestore.Remove(overlay);
            weak.TryGetTarget(out restore);
        }

        _dialogMotionCards.TryGetValue(overlay, out FrameworkElement? motionCard);

        void FinalizeUnmount()
        {
            if (RootGrid.Children.Contains(overlay))
                RootGrid.Children.Remove(overlay);

            overlay.KeyboardAccelerators.Clear();
            _dialogMotionCards.Remove(overlay);

            if (restore != null)
            {
                restore.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                {
                    if (restore.IsLoaded &&
                        restore.IsEnabled &&
                        restore.Visibility == Visibility.Visible &&
                        restore.XamlRoot != null)
                    {
                        restore.Focus(FocusState.Programmatic);
                    }
                });
            }
        }

        bool smoke = Environment.GetCommandLineArgs().Any(x =>
            string.Equals(x, "--dialog-lifecycle-smoke", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x, "--release-ui-smoke", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x, "--progress-lifecycle-smoke", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x, "--keyboard-activation-smoke", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(x, "--community-cursor-layout-smoke", StringComparison.OrdinalIgnoreCase));

        // Smoke/layout probes assert tree teardown synchronously. Runtime dialogs still get the
        // full iOS-style exit animation; test-only modes bypass it so QA cannot race the compositor.
        if (!smoke && motionCard != null && MotionEnabled)
            AnimateDialogOut(overlay, motionCard, FinalizeUnmount);
        else
            FinalizeUnmount();
    }

    internal string RunDialogLifecycleSmoke()
    {
        ValidateDialogLayoutSmoke();
        var warning = WarningBrush();
        var header = CreateDialogHeader("Dialog", "Popis", warning);
        var action = StyledDialogButton("Použít", true, () => Task.CompletedTask);
        if (header.Children.Count != 2 || header.Children[0] is not TextBlock title || title.FontSize != 20 ||
            header.Children[1] is not TextBlock subtitle || !ReferenceEquals(subtitle.Foreground, warning) ||
            action.Height != 36 || action.MinHeight > 36)
            throw new InvalidOperationException("Shared dialog header and actions must retain the compact layout.");
        var overlay = CreateDialogOverlay(12790);
        var card = CreateDialogCard(520, 460, z: 36);
        card.Child = new Grid();
        bool closed = false;
        int closeCount = 0;

        void CloseOnce()
        {
            if (closed) return;
            closed = true;
            closeCount++;
            UnmountDialog(overlay);
        }

        var close = MountDialog(overlay, card, CloseOnce);
        if (close == null) throw new InvalidOperationException("Dialog close button nebyl vytvořen.");
        if (_darkTheme && (card.Background is not AcrylicBrush || !ReferenceEquals(card.Background, DialogModalCardBrush())))
            throw new InvalidOperationException("Mounted dialog must retain its readable in-app acrylic surface.");
        if (overlay.KeyboardAccelerators.Count == 0)
            throw new InvalidOperationException("Dialog nemá Escape accelerator.");
        if (!RootGrid.Children.Contains(overlay))
            throw new InvalidOperationException("Dialog nebyl připojen do RootGrid.");

        CloseOnce();
        CloseOnce();

        if (RootGrid.Children.Contains(overlay))
            throw new InvalidOperationException("Dialog zůstal po close připojený.");
        if (closeCount != 1)
            throw new InvalidOperationException($"Dialog close nebyl idempotentní: count={closeCount}.");

        string community = RunCommunityCursorPopupLifecycleSmoke();
        return "DIALOG_LIFECYCLE_SMOKE_OK closeButton=yes escape=yes idempotent=yes • " + community;
    }


}
