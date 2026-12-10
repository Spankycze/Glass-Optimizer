using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CursorApplySelectedAsyncPhase(CursorPopupState state, CommunityCursorPack packToApply)
    {
            try
            {
                LogService.Info("cursor", $"COMMUNITY_APPLY_START id={packToApply.Id} name={packToApply.Name}");
                state.ApplyCts?.Dispose();
                state.ApplyCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
                System.Threading.CancellationToken applyToken = state.ApplyCts.Token;
                Task applyTask = Task.Run(() => CursorCommunityPackService.Apply(packToApply), applyToken);
                state.PendingApplyTask = applyTask;
                await applyTask.WaitAsync(TimeSpan.FromSeconds(8), applyToken);

                applyToken.ThrowIfCancellationRequested();
                if (state.Closed) return;
                LogService.Info("cursor", $"COMMUNITY_APPLY_OK id={packToApply.Id} name={packToApply.Name}");
                _cursorStatusText = "Aktivováno: " + packToApply.Name;
                state.Status.Text = "Aktivováno • " + packToApply.Name;
                state.Applied = true;
                state.Applying = false;
                CursorCloseDialog(state);
            }
            catch (OperationCanceledException)
            {
                if (!state.Closed)
                    state.Status.Text = "Aplikování zrušeno.";
            }
            catch (TimeoutException ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_TIMEOUT id={packToApply.Id} name={packToApply.Name}", ex);
                try { state.ApplyCts?.Cancel(); } catch { }
                if (!state.Closed)
                    state.Status.Text = "Aplikování trvalo příliš dlouho. Můžeš zkusit pack znovu.";
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", $"COMMUNITY_APPLY_FAIL id={packToApply.Id} name={packToApply.Name}", ex);
                if (!state.Closed) state.Status.Text = "Apply selhal • " + ex.Message;
            }
            finally
            {
                state.Applying = false;
                state.ApplyCts?.Dispose();
                state.ApplyCts = null;
                if (!state.Closed)
                {
                    state.Search.IsEnabled = true;
                    state.CategoryScroll.IsEnabled = true;
                    state.CardsScroll.IsEnabled = true;
                    state.ApplyActionButton.IsEnabled = state.RebuildState.SelectedPack != null;
                    state.CloseActionButton.IsEnabled = true;
                    if (state.PopupCloseButton != null) state.PopupCloseButton.IsEnabled = true;
                }
            }
    }
}
