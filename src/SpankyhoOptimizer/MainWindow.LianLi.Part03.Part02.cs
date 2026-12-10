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
    private async Task RunFanTelemetryLoopAsync(CancellationToken token, int generation)
    {
        while (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "lianli")
        {
            if (!await RunFanTelemetryIterationPhaseAsync(token, generation)) break;
        }
    }

    private async Task RunRgbPreviewLoopAsync(CancellationToken token, int generation)
    {
        while (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "lianli")
        {
            await Task.Delay(40, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) break;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (generation != _navigationGeneration || _section != "lianli" || _lianLiPreviewBrush == null || !_lianLiPreviewAnimated) return;
                _lianLiPreviewPhase = (_lianLiPreviewPhase + 1) % 120;
                double t = (Math.Sin(_lianLiPreviewPhase * Math.PI / 60d - Math.PI / 2d) + 1d) * 0.5d;
                Color a = ParseColor(_lianLiPreviewA);
                Color b = ParseColor(_lianLiPreviewB);
                _lianLiPreviewBrush.Color = LerpColor(a, b, t);
                UpdateFanRingPreview(a, b);
            });
        }
    }

    private async Task RefreshLianLiStatusAsync(int generation)
    {
        CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            var info = await Task.Run(LianLiSlInfinityService.Detect, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "lianli" || _lianLiStatus == null) return;
                if (!info.Present)
                {
                    SetFanStatus("Lian Li controller 0CF2:A102 nebyl nalezen.", false);
                    SafeTaskService.Forget(ShowSectionAsync("overview"), "lianli", "Leave unsupported fan page");
                    return;
                }
                SetFanStatus(info.Present
                    ? "Připojeno • Lian Li UNI FAN SL-Infinity • Direct HID"
                    : "Lian Li controller 0CF2:A102 nebyl nalezen.", info.Present);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Normal window shutdown.
        }
    }

    private async Task RunLianLiActionAsync(Action action, string success)
    {
        CancellationToken token = _windowLifetimeCts.Token;
        int generation = _navigationGeneration;
        var status = _lianLiStatus;
        bool entered = false;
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

    private static async Task EnsureLianLiSupportedAsync(CancellationToken token)
    {
        var info = await Task.Run(LianLiSlInfinityService.Detect, token).ConfigureAwait(false);
        if (!info.Present)
            throw new InvalidOperationException("Lian Li controller 0CF2:A102 nebyl nalezen.");
    }

    private static bool IsLianLiSupported()
    {
        return LianLiSlInfinityService.Detect().Present;
    }

    private void SetFanStatus(string text, bool ok)
    {
        if (_lianLiStatus == null) return;
        _lianLiStatus.Text = text;
        _lianLiStatus.Foreground = ok ? SuccessBrush() : WarningBrush();
    }

    private static Brush BuildEffectGradient(string a, string b)
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        gradient.GradientStops.Add(new GradientStop { Color = ParseColor(a), Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = ParseColor(b), Offset = 1 });
        return gradient;
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0d, 1d);
        return Color.FromArgb(
            255,
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static Color ParseColor(string value)
    {
        string text = value.Trim().TrimStart('#');
        if (uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return Microsoft.UI.Colors.Magenta;
    }

    private static bool TryParseRgb(string? value, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        string text = (value ?? string.Empty).Trim().TrimStart('#');
        return text.Length == 6
            && byte.TryParse(text.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
            && byte.TryParse(text.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
            && byte.TryParse(text.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }
}
