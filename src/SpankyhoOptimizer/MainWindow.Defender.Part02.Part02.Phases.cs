using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunDefenderDisableAsyncPhase()
    {
        try
        {
            if (!await WindowsActions.EnsureRecentRestorePointAsync("Spankyho Optimizer - Before Defender changes"))
            {
                ShowActionFeedback(
                    "Defender AV",
                    ActionFeedbackKind.Failed,
                    "Bod obnovení se nepodařilo vytvořit, takže se Defender nemění.");
                return;
            }

            await WindowsActions.MaxDisableDefenderAsync();
            var verify = CatalogService.GetDefenderTweaks().Where(x => x.Id != "def.firewall").ToList();
            await _engine.DetectAsync(verify);
            int confirmed = verify.Count(x => x.IsLoaded && x.Current);
            int unknown = verify.Count(x => !x.IsLoaded);
            string resultText = $"Ověření dokončeno: {confirmed}/{verify.Count} požadovaných změn je potvrzených. Nezjištěno: {unknown}.";
            ShowActionFeedback(
                "Defender AV",
                confirmed == verify.Count && unknown == 0 ? ActionFeedbackKind.Verified : ActionFeedbackKind.Info,
                resultText);
        }
        catch (Exception ex)
        {
            LogService.Error("Defender disable failed", ex);
            ShowActionFeedback("Defender AV", ActionFeedbackKind.Failed, "Vypnutí Defenderu selhalo: " + ex.Message);
        }
        finally
        {
            await RefreshDefenderPageAsync();
        }
    }
}
