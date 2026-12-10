using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Border? _componentsContextCard;

    private void BuildComponentsContextActions()
    {
        if (_componentsContextCard != null)
        {
            AttachCachedElement(_componentsContextCard);
            return;
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(PrimaryQuickButton("Doporučené podle toho, co používám", ShowComponentsContextDialogAsync));
        row.Children.Add(new TextBlock
        {
            Text = "Recommended respektuje funkce, které označíš jako používané.",
            Opacity = .65,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });

        _componentsContextCard = BuildDashboardExpander(
            "Recommended podle používání",
            "Služby a komponenty podle reálného použití PC",
            row);
        ContentStack.Children.Add(_componentsContextCard);
    }

    private async Task ShowComponentsContextDialogAsync()
    {
        var (setupHandled, componentSub, shownOptions, contextTweaks, navigationGeneration, navigationToken) = await ShowComponentsContextSetupPhaseAsync();
        if (setupHandled) return;
        var (dialogHandled, savedProfile, keep, displayedKeys) = await ShowComponentsContextDialogPhaseAsync(componentSub, shownOptions, contextTweaks, navigationGeneration, navigationToken);
        if (dialogHandled) return;
        await ShowComponentsContextApplyPhaseAsync(componentSub, shownOptions, contextTweaks, navigationGeneration, navigationToken, savedProfile, keep, displayedKeys);
    }

    // A queued plan is advisory, not permission to overwrite a row that the
    // user or a background Windows refresh changed after confirmation.
    internal static bool TryStageComponentRecommendation(
        TweakDefinition tweak, int expectedRevision, RecommendationDecision? decision)
    {
        if (!tweak.IsLoaded || tweak.IsBusy || tweak.Revision != expectedRevision)
            return false;
        tweak.Pending = decision is { Eligible: true } ? decision.Enable : tweak.Current;
        return true;
    }

    private readonly record struct ContextOption(string Key, string Label);

    private static readonly ContextOption[] ServiceContextOptions =
    {
        new("printer","Tiskárna / Print Spooler"), new("bluetooth","Bluetooth / BT audio"),
        new("xbox","Xbox / Game Pass"), new("bio","Windows Hello / biometrie"), new("phone","Phone Link"),
        new("smartcard","Smart Card"), new("sensors","Senzory"), new("camera","Kamera / skener"),
        new("hotspot","Mobile Hotspot / sdílení internetu"), new("rdp","Remote Desktop"), new("vpn","VPN / Remote Access"),
        new("discovery","Network Discovery / UPnP"), new("webdav","WebDAV"), new("touch","Dotyk / pero"), new("winrm","WinRM / Event Collector")
    };

    private static readonly ContextOption[] DriverContextOptions =
    {
        new("bluetooth","Bluetooth zařízení / BT audio / gamepad"), new("cdrom","CD/DVD nebo ISO mount"),
        new("serial","COM / sériová zařízení"), new("parallel","LPT / paralelní zařízení"),
        new("vpn","VPN / WAN / PPP"), new("iscsi","iSCSI / síťové storage"),
        new("discovery","Starší LAN discovery / NetBIOS"), new("hotspot","Mobile Hotspot / Miracast / Virtual Wi-Fi")
    };

    private static readonly ContextOption[] TaskContextOptions =
    {
        new("Telemetry","Telemetry"), new("Feedback","Feedback"), new("Maps","Offline mapy"),
        new("Office","Microsoft Office"), new("Family","Family Safety"), new("Location","Poloha"),
        new("Updates","Automatické aktualizace aplikací")
    };

    private ContextOption[] ContextOptionsForCurrentSub() =>
        _sub == "Služby" ? ServiceContextOptions :
        _sub == "Ovladače" ? DriverContextOptions :
        TaskContextOptions;

}
