using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task RepairApprovedRegistryDefaultsAsync()
    {
        string[] groups = WindowsDefaultGuardService.ApprovedMachineGroups();
        if (groups.Length == 0)
        {
            await ShowMessageAsync("Hlídání registrů Windows",
                "Nemáš schválené žádné systémové registry (HKLM). Zapni nejprve společné hlídání.");
            return;
        }

        try
        {
            // Elevation only after this explicit button press, with readback
            // and recovery handled by the existing guarded worker operation.
            var result = await WorkerClientService.RunAsync<DefaultGuardMachineRepairResult>(
                "default-guard-repair",
                WorkerPayloads.Encode(new DefaultGuardMachineRepairRequest(groups)),
                timeout: TimeSpan.FromSeconds(90),
                token: _windowLifetimeCts.Token);
            bool incomplete = result.RemainingAfter != 0 || result.UnverifiedAfter != 0;
            await ShowMessageAsync(incomplete
                    ? "Registry – oprava není úplná"
                    : "Registry – oprava dokončena",
                "Sledováno: " + result.TrackedValues +
                "\nOpraveno: " + result.AppliedChanges +
                "\nZbývá odchylek: " + result.RemainingAfter +
                "\nNelze ověřit: " + result.UnverifiedAfter +
                (incomplete ? "\nNěkteré hodnoty nelze potvrdit jako výchozí." : "") +
                "\nSíťová karta ani Green Ethernet nebyly měněny.");
        }
        catch (Exception ex)
        {
            LogService.Error("default-guard", "Manual AI registry restore failed", ex);
            await ShowMessageAsync("Registry – oprava se nezdařila",
                ex.Message + "\nNepotvrzené změny nejsou označené jako opravené.");
        }
    }

    // Build counts and top 24 on the worker, not via repeated UI LINQ Count
    // passes. Sorting a Take-limited view leaves cached source data untouched.
    private static AiActionSnapshot BuildAiActionsSnapshot(
        IReadOnlyList<AiSystemRuntimeItemState> source,
        IReadOnlyList<AiSystemActionHistoryEntry> history)
    {
        int managed = 0, sleeping = 0, blocked = 0;
        int recoveryRequired = 0;
        int protectedItems = 0, unavailable = 0, unreadable = 0, other = 0;
        foreach (var item in source)
        {
            if (item.Managed) managed++;
            if (item.Sleeping) sleeping++;
            if (AiRuntimeBlockedSummaryPolicy.RequiresManualRecovery(item.BlockedReason))
                recoveryRequired++;
            // Optional Wi-Fi/printer/per-user observations are inventory,
            // not failed mutation attempts. Agree with the overview counter.
            if (AiOptionalFeatureSummaryPolicy.IsPassiveObservation(item))
                continue;
            switch (AiRuntimeBlockedSummaryPolicy.Classify(item.BlockedReason))
            {
                case AiRuntimeBlockedSummaryPolicy.Category.Protected: protectedItems++; blocked++; break;
                // Optional component absent from this Windows installation is
                // an inventory fact, NOT a failed/blocked AI intervention.
                case AiRuntimeBlockedSummaryPolicy.Category.Unavailable:
                    if (item.Managed || item.Sleeping) { protectedItems++; blocked++; }
                    else unavailable++;
                    break;
                case AiRuntimeBlockedSummaryPolicy.Category.Unreadable:
                    if (item.Managed || item.Sleeping) { protectedItems++; blocked++; }
                    else unreadable++;
                    break;
                case AiRuntimeBlockedSummaryPolicy.Category.Other: other++; blocked++; break;
            }
        }
        // Retain missing/unreadable items in the visible inventory; do not
        // pretend they never existed or that a user removed them. Prefer real
        // AI-owned actions, vetoes and failures when the panel has only 8 rows.
        AiSystemRuntimeItemState[] visible = source
            .OrderByDescending(x => AiRuntimeBlockedSummaryPolicy.RequiresManualRecovery(x.BlockedReason))
            .ThenByDescending(x => x.Managed || x.Sleeping)
            .ThenByDescending(AiOptionalFeatureSummaryPolicy.CountsAsBlocked)
            .ThenBy(x => x.Kind)
            .ThenBy(x => x.Id)
            .Take(8).ToArray();
        return new(source.Count, managed, sleeping, blocked,
            recoveryRequired, new(protectedItems, unavailable, other, Unreadable: unreadable),
            visible, history.ToArray());
    }

    // Read-only explanation tailored to the actual Windows generation.
    // AI discovery lists historically included retired Windows services;
    // those entries are NOT proof the user removed a service manually.
    private static string ExplainMissingWindowsComponent(
        string kind, string id, int windowsBuild)
    {
        if (!string.Equals(kind, "service", StringComparison.OrdinalIgnoreCase))
            return "Windows tuto položku pod uvedeným názvem nenašel. Není to důkaz ručního odstranění.";
        if (windowsBuild >= 26100 &&
            string.Equals(id, "AJRouter", StringComparison.OrdinalIgnoreCase))
            return "AllJoyn Router byl Microsoftem odstraněn ve Windows 11 24H2; ve 26H2 se již neočekává.";
        if (windowsBuild >= 26100 &&
            string.Equals(id, "SharedRealitySvc", StringComparison.OrdinalIgnoreCase))
            return "Souvisí s prostorovými funkcemi starších Windows. Windows Mixed Reality bylo odstraněno od 24H2; chybějící služba nemusí znamenat závadu.";
        if (string.Equals(id, "Fax", StringComparison.OrdinalIgnoreCase))
            return "Windows Fax and Scan je volitelná funkce a od Windows 11 22H2 není standardně předinstalovaná.";
        if (string.Equals(id, "WMPNetworkSvc", StringComparison.OrdinalIgnoreCase))
            return "Sdílení médií klasického Windows Media Playeru. Jeho služba není nezbytná pro běžný provoz systému.";
        if (string.Equals(id, "diagnosticshub.standardcollector.service", StringComparison.OrdinalIgnoreCase))
            return "Sběrač Microsoft Diagnostics Hub; v tomto sestavení jeho povinnou přítomnost nelze potvrdit.";
        return "Windows tuto službu pod daným názvem nenalezl; neznamená to, že ji uživatel odstranil.";
    }
}
