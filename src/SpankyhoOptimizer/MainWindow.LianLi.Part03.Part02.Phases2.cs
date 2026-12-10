using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;
using Windows.UI;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunLianLiActionAsyncPhase(Action action, string success, CancellationToken token, int generation, TextBlock? status, bool entered)
    {
        try
        {
            entered = await _lianLiActionGate.WaitAsync(0, token).ConfigureAwait(false);
            if (!entered)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "lianli" && ReferenceEquals(_lianLiStatus, status))
                        SetFanStatus("Ventilátory: předchozí příkaz ještě probíhá.", false);
                });
                return;
            }

            await EnsureLianLiSupportedAsync(token).ConfigureAwait(false);
            await Task.Run(action, token).ConfigureAwait(false);
            if (!token.IsCancellationRequested)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (generation == _navigationGeneration && _section == "lianli" && ReferenceEquals(_lianLiStatus, status)) SetFanStatus(success, true);
                });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Normal window shutdown.
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Direct controller action failed", ex);
            if (!token.IsCancellationRequested)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (generation == _navigationGeneration && _section == "lianli" && ReferenceEquals(_lianLiStatus, status)) SetFanStatus("Ventilátory: " + ex.Message, false);
                });
        }
        finally
        {
            if (entered) _lianLiActionGate.Release();
        }
    }
}
