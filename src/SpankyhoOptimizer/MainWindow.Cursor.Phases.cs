using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed class CursorPageState
    {
        internal int Generation { get; set; }
        internal System.Diagnostics.Stopwatch Phase { get; set; } = null!;
        internal StackPanel Body { get; set; } = null!;
        internal TextBlock ActivePackText { get; set; } = null!;
        internal StackPanel ActivePreviewRow { get; set; } = null!;
        internal TextBlock StatusText { get; set; } = null!;
        internal bool Applying { get; set; }
        internal CommunityCursorPack[] Packs { get; set; } = Array.Empty<CommunityCursorPack>();
    }

    private void BuildCursorShell(CursorPageState state)
    {
        state.Generation = _navigationGeneration;
        state.Phase = System.Diagnostics.Stopwatch.StartNew();

        ContentStack.Children.Add(BuildSectionHero(
            "cursor",
            "Kurzory",
            "Cursor library",
            "Vyber cursor pack přímo tady, zkontroluj náhled a aplikuj ho. Zůstane aktivní, dokud nezvolíš jiný.",
            new StackPanel()));

        state.Body = new StackPanel { Spacing = 10 };
        state.ActivePackText = new TextBlock
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.ActivePreviewRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        state.StatusText = new TextBlock
        {
            Text = _cursorStatusText,
            FontSize = 11.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.Body.Children.Add(state.ActivePackText);
        state.Body.Children.Add(state.ActivePreviewRow);
        state.Body.Children.Add(state.StatusText);
        state.Body.Children.Add(new TextBlock
        {
            Text = "Zeleně označené packy jsou animované a jsou seřazené nahoře.",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
    }

    private StackPanel CursorBuildPreviewRow(CommunityCursorPack pack)
    {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (string role in new[] { "Arrow", "Hand", "IBeam", "Wait" })
                row.Children.Add(BuildCommunityPreview(System.IO.Path.Combine(pack.Folder, "_preview", role + ".png")));
            return row;
    }

    private void CursorShowActivePack(CursorPageState state, CommunityCursorPack pack)
    {
            state.ActivePackText.Text = "Aktivní cursor pack: " + pack.Name;
            state.ActivePackText.Foreground = TextPrimaryBrush();
            state.ActivePreviewRow.Children.Clear();
            state.ActivePreviewRow.Children.Add(CursorBuildPreviewRow(pack));
    }

    private async Task CursorApplyPackAsync(CursorPageState state, CommunityCursorPack pack, Button button)
    {
            if (state.Applying || _cursorApplyInProgress) return;
            state.Applying = true;
            _cursorApplyInProgress = true;
            button.IsEnabled = false;
            state.StatusText.Text = "Aplikuji • " + pack.Name + "…";
            try
            {
                LogService.Info("cursor", $"COMMUNITY_APPLY_START id={pack.Id} name={pack.Name}");
                await Task.Run(() => CursorCommunityPackService.Apply(pack));
                _cursorStatusText = "Aktivováno: " + pack.Name;
                CursorShowActivePack(state, pack);
                state.StatusText.Text = "Aktivováno • " + pack.Name;
                ShowActionFeedback("Kurzory", ActionFeedbackKind.Verified, pack.Name + " je aktivní.");
                LogService.Info("cursor", $"COMMUNITY_APPLY_OK id={pack.Id} name={pack.Name}");
            }
            catch (Exception ex)
            {
                state.StatusText.Text = "Apply selhal • " + ex.Message;
                LogService.Error("cursor", $"COMMUNITY_APPLY_FAIL id={pack.Id} name={pack.Name}", ex);
                ShowActionFeedback("Kurzory", ActionFeedbackKind.Failed, ex.Message);
            }
            finally
            {
                state.Applying = false;
                _cursorApplyInProgress = false;
                button.IsEnabled = true;
            }
    }

    private void BuildCursorPacksPhase(CursorPageState state)
    {
        state.Packs = CursorCommunityPackService.LoadBundledPacks()
            .OrderByDescending(p => p.AnimatedRoleCount >= 15)
            .ThenBy(p => CursorPackRank(p.Id))
            .ThenByDescending(p => p.AnimatedRoleCount)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        CommunityCursorPack? activePack = state.Packs.FirstOrDefault(p =>
            string.Equals(p.Id, CursorCommunityPackService.CurrentCommunityPackId, StringComparison.OrdinalIgnoreCase));
        if (activePack != null)
            CursorShowActivePack(state, activePack);
        else
        {
            state.ActivePackText.Text = "Žádný cursor pack není aktuálně označený jako aktivní.";
            state.ActivePackText.Foreground = TextPrimaryBrush();
        }

        BuildCursorPacksPhasePhase(state);
    }

    private async Task CursorRefreshDetectedPackAsync(CursorPageState state)
    {
            try
            {
                var detected = await Task.Run(() =>
                {
                    CursorCommunityPackService.SyncDetectedActivePackMetadata();
                    string? id = CursorCommunityPackService.CurrentCommunityPackId;
                    return CursorCommunityPackService.LoadBundledPacks()
                        .FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                }).ConfigureAwait(false);

                if (state.Generation != _navigationGeneration || _section != "cursor") return;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (state.Generation != _navigationGeneration || _section != "cursor" || state.ActivePackText.Parent == null) return;
                    if (detected != null)
                        CursorShowActivePack(state, detected);
                    else
                    {
                        state.ActivePackText.Text = "Žádný cursor pack není aktuálně označený jako aktivní.";
                        state.ActivePreviewRow.Children.Clear();
                    }
                });
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", "Deferred cursor readback failed", ex);
                if (state.Generation != _navigationGeneration || _section != "cursor") return;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (state.Generation != _navigationGeneration || _section != "cursor" || state.ActivePackText.Parent == null) return;
                    state.ActivePackText.Text = "Aktivní cursor pack se nepodařilo ověřit: " + ex.Message;
                    state.ActivePackText.Foreground = WarningBrush();
                    ShowActionFeedback("Kurzory", ActionFeedbackKind.Failed, ex.Message);
                });
            }
    }
}
