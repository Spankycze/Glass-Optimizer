using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunSpicetifyActionAsyncPhase(string title, Func<CancellationToken, Task<ProcessResult>> action, CancellationToken token, bool refresh = true)
    {
        int operationGeneration = _navigationGeneration;
        bool IsCurrentOperation() => operationGeneration == _navigationGeneration && _section == "spicetify" && !token.IsCancellationRequested;
        try
        {
            ProcessResult result = await action(token);
            if (!IsCurrentOperation()) return;
            string output = string.Join(Environment.NewLine, new[] { result.StdOut.Trim(), result.StdErr.Trim() }.Where(x => x.Length > 0));
            if (output.Length > 5000) output = output[^5000..];
            if (!result.Success)
            {
                string detail = string.IsNullOrWhiteSpace(output)
                    ? $"Operace selhala (exit {result.ExitCode})."
                    : output;
                ShowActionFeedback(title, ActionFeedbackKind.Failed, detail.Length > 220 ? detail[..220] + "…" : detail);
                await ShowStyledInfoAsync(title, detail);
                return;
            }
            ShowActionFeedback(title, ActionFeedbackKind.Applied, "Operace dokončena a stav bude znovu načten.");
            if (!string.IsNullOrWhiteSpace(output)) await ShowStyledInfoAsync(title, output);
            if (refresh && IsCurrentOperation()) { InvalidateSpicetifyPageCache(); await ShowSectionAsync("spicetify"); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("spicetify", title + " failed", ex);
            if (!IsCurrentOperation()) return;
            ShowActionFeedback(title, ActionFeedbackKind.Failed, ex.Message);
            await ShowStyledInfoAsync(title, ex.Message);
        }
    }
}

