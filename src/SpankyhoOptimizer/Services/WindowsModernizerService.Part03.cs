using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{
    public static async Task RestoreNetworkAsync(CancellationToken token)
    {
        // The scan cache must stop vouching for the pre-restore state even when a
        // dispatched worker call is lost or a mid-method tool failure aborts the
        // remaining registry restores.
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-network-restore", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
                return;
            }

            var b = LoadBackup();
            RestoreRegBatch(new[]{"*RssBaseProcGroup","*RssBaseProcNumber","*RSSMaxProcGroup","*RssMaxProcNumber"}.Select(n=>"network."+n));
            if (b.Values.TryGetValue("network.mtu", out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int mtu))
            {
                // Restore on the adapter that was backed up; older backups without the name keep the previous fastest-active fallback.
                string? backedUpAdapter = b.Values.GetValueOrDefault("network.mtu.adapter");
                var all = NetworkInterface.GetAllNetworkInterfaces();
                var nic = (!string.IsNullOrWhiteSpace(backedUpAdapter) ? all.FirstOrDefault(n=>n.Name.Equals(backedUpAdapter, StringComparison.OrdinalIgnoreCase)) : null)
                    ?? (string.IsNullOrWhiteSpace(backedUpAdapter) ? all.Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.OperationalStatus==OperationalStatus.Up).OrderByDescending(n=>n.Speed).FirstOrDefault() : null);
                if (nic != null) await RunAsync("netsh.exe", $"interface ipv4 set subinterface \"{nic.Name}\" mtu={mtu} store=persistent", token, true);
            }
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
    }

    public static async Task<string> AnalyzeFixedDrivesAsync(CancellationToken token)
    {
        var sb = new StringBuilder();
        foreach (string root in RustNativeCore.TryGetFixedDriveRoots() ?? Array.Empty<string>())
        {
            string letter = root.TrimEnd('\\');
            var r=await RunAsync("defrag.exe", $"{letter} /A /U /V", token, true);
            sb.Append(letter).Append(": ").Append(r.ExitCode==0?"OK":"check").Append(" | ");
        }
        return sb.ToString().TrimEnd(' ', '|');
    }

    public static async Task<string> RetrimFixedDrivesAsync(CancellationToken token)
    {
        if (ShouldBrokerPrivilegedMutation)
            return await WorkerClientService.RunAsync<string>("modernizer-retrim", timeout: TimeSpan.FromMinutes(15), token: token).ConfigureAwait(false);

        var sb = new StringBuilder();
        foreach (string root in RustNativeCore.TryGetFixedDriveRoots() ?? Array.Empty<string>())
        {
            string letter = root.TrimEnd('\\');
            var r=await RunAsync("defrag.exe", $"{letter} /L /U /V", token, true);
            sb.Append(letter).Append(": ").Append(r.ExitCode==0?"Retrim OK":"check").Append(" | ");
        }
        return sb.ToString().TrimEnd(' ', '|');
    }

    public static async Task ApplyUiBaselineAsync(CancellationToken token)
    {
        var regs = new (string id, RegistryHive hive, string path, string name, int value)[] {
            ("ui.launchTo",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","LaunchTo",1),
            ("ui.hideExt",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","HideFileExt",0),
            ("ui.syncNotif",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ShowSyncProviderNotifications",0),
            ("ui.trackDocs",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","Start_TrackDocs",0),
            ("ui.taskview",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ShowTaskViewButton",0),
            ("ui.widgets",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarDa",0),
            ("ui.chat",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarMn",0),
            ("ui.altTab",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","MultiTaskingAltTabFilter",3),
            ("ui.snap",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","EnableSnapAssistFlyout",1),
            ("ui.endTask",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings","TaskbarEndTask",1),
            ("ui.searchWeb",RegistryHive.CurrentUser,@"Software\Policies\Microsoft\Windows\Explorer","DisableSearchBoxSuggestions",1),
            ("ui.searchHist",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\SearchSettings","IsDeviceSearchHistoryEnabled",0),
            ("ui.searchMsa",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\SearchSettings","IsMSACloudSearchEnabled",0),
            ("ui.searchAad",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\SearchSettings","IsAADCloudSearchEnabled",0),
            ("ui.searchFeed",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\SearchSettings","IsMSFTSearchFeedEnabled",0),
            ("ui.searchLoc",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Search","AllowSearchToUseLocation",0),
            ("ui.softLanding",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","SoftLandingEnabled",0),
            ("ui.lockOverlay",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","RotatingLockScreenOverlayEnabled",0),
            ("ui.content338388",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","SubscribedContent-338388Enabled",0),
            ("ui.content338389",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","SubscribedContent-338389Enabled",0),
            ("ui.content353694",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","SubscribedContent-353694Enabled",0),
            ("ui.content353696",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager","SubscribedContent-353696Enabled",0),
            ("ui.hover1",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ExtendedUIHoverTime",100),
            ("ui.hover2",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ThumbnailLivePreviewHoverTime",100),
            ("ui.taskbarAnimations",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarAnimations",1),
            ("ui.taskbarAlign",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarAl",0),
            ("ui.taskbarLabels",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarGlomLevel",2),
            ("ui.taskbarLabelsMulti",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","MMTaskbarGlomLevel",2),
            ("ui.taskbarSmall",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","TaskbarSmallIcons",0),
            ("ui.darkApps",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0),
            ("ui.darkSystem",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0),
            ("ui.transparency",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1),
            ("ui.listAlpha",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ListviewAlphaSelect",1),
            ("ui.listShadow",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ListviewShadow",1),
            ("ui.previewDesktop",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","DisablePreviewDesktop",0),
            ("ui.thumbs",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","IconsOnly",0),
            ("ui.thumbCache",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","DisableThumbnailCache",0),
            ("ui.previewHandlers",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","ShowPreviewHandlers",1),
            ("ui.networkThumbsDb",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer","DisableThumbsDBOnNetworkFolders",1),
            ("ui.separateProcess",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced","SeparateProcess",0),
            ("ui.colorPrev",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\DWM","ColorPrevalence",0)
        };
        foreach(var x in regs){ BackupReg(x.id,x.hive,x.path,x.name); SetDword(x.hive,x.path,x.name,x.value); }
        BackupReg("ui.accentInactive",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\DWM","AccentColorInactive");
        DeleteValue(RegistryHive.CurrentUser,@"Software\Microsoft\Windows\DWM","AccentColorInactive");
        // Explorer restart can fail or be canceled after the writes landed; the
        // scan cache must not keep the pre-apply snapshot in that case.
        try
        {
            await RestartExplorerAsync(token);
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        if (!UiBaselineMatches())
            throw new InvalidOperationException("Windows UI baseline read-back nepotvrdil cílové nastavení.");
    }

    public static async Task RestoreUiBaselineAsync(CancellationToken token)
    {
        string[] ids={"ui.launchTo","ui.hideExt","ui.syncNotif","ui.trackDocs","ui.taskview","ui.widgets","ui.chat","ui.altTab","ui.snap","ui.endTask","ui.searchWeb","ui.searchHist","ui.searchMsa","ui.searchAad","ui.searchFeed","ui.searchLoc","ui.softLanding","ui.lockOverlay","ui.content338388","ui.content338389","ui.content353694","ui.content353696","ui.hover1","ui.hover2","ui.taskbarAnimations","ui.taskbarAlign","ui.taskbarLabels","ui.taskbarLabelsMulti","ui.taskbarSmall","ui.darkApps","ui.darkSystem","ui.transparency","ui.listAlpha","ui.listShadow","ui.previewDesktop","ui.thumbs","ui.thumbCache","ui.previewHandlers","ui.networkThumbsDb","ui.separateProcess","ui.colorPrev","ui.accentInactive"};
        RestoreRegBatch(ids);
        try
        {
            await RestartExplorerAsync(token);
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        string[] mismatched=ids.Where(id=>!RegistryBackupMatches(id)).ToArray();
        if(mismatched.Length>0)
            throw new InvalidOperationException("Windows UI restore read-back mismatch: "+string.Join(", ",mismatched));
    }


    public static async Task<string> RunPostLoginAuditAsync(int seconds, CancellationToken token)
    {
        seconds = Math.Clamp(seconds, 10, 300);
        token.ThrowIfCancellationRequested();
        var beforeSnapshot = RustNativeCore.TryGetProcessUsageSnapshot()
            ?? throw new InvalidOperationException("NativeCore process usage snapshot is unavailable.");
        var before = beforeSnapshot.ToDictionary(x => x.Id, x => x.CpuTicks / 10_000_000d);
        await Task.Delay(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var afterSnapshot = RustNativeCore.TryGetProcessUsageSnapshot()
            ?? throw new InvalidOperationException("NativeCore process usage snapshot is unavailable.");
        var rows = new List<(string Name,double Cpu,long Private)>();
        foreach (var process in afterSnapshot)
        {
            token.ThrowIfCancellationRequested();
            if (!before.TryGetValue(process.Id, out double old)) continue;
            double delta = Math.Max(0, process.CpuTicks / 10_000_000d - old);
            if (delta < 0.05) continue;
            rows.Add((process.Name, delta, process.PrivateBytes));
        }
        var top = rows.OrderByDescending(x => x.Cpu).Take(5)
            .Select(x => $"{x.Name} {x.Cpu:0.0}s/{x.Private/1048576d:0}MB");
        return string.Join(" • ", top);
    }

    private static bool UiBaselineMatches()
    {
        return ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowTaskViewButton") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarGlomLevel") == 2
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "MMTaskbarGlomLevel") == 2
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarSmallIcons") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewAlphaSelect") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ListviewShadow") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisablePreviewDesktop") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer", "DisableThumbsDBOnNetworkFolders") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SeparateProcess") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\DWM", "ColorPrevalence") == 0;
    }

    private static bool SearchCleanupMatches()
    {
        return ReadDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions") == 1
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDeviceSearchHistoryEnabled") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsMSACloudSearchEnabled") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsAADCloudSearchEnabled") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\SearchSettings", "IsMSFTSearchFeedEnabled") == 0
            && ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "AllowSearchToUseLocation") == 0;
    }

    private static bool FileDialogProfileMatches()
    {
        string root = @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar";
        string u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.Equals(ReadString(RegistryHive.CurrentUser, root, "Place0"), Path.Combine(u, "Desktop"), StringComparison.OrdinalIgnoreCase)
            && string.Equals(ReadString(RegistryHive.CurrentUser, root, "Place1"), Path.Combine(u, "Downloads"), StringComparison.OrdinalIgnoreCase)
            && string.Equals(ReadString(RegistryHive.CurrentUser, root, "Place2"), Path.Combine(u, "Projects"), StringComparison.OrdinalIgnoreCase)
            && string.Equals(ReadString(RegistryHive.CurrentUser, root, "Place3"), Path.Combine(u, "Documents"), StringComparison.OrdinalIgnoreCase);
    }


    private readonly record struct ActiveNetworkAdapter(string Id, int? Mtu);


    private static string? FindNicClassPath(string guid){const string root=@"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";using var k=Registry.LocalMachine.OpenSubKey(root);if(k==null)return null;foreach(var n in k.GetSubKeyNames()){using var s=k.OpenSubKey(n);if(string.Equals((s?.GetValue("NetCfgInstanceId")?.ToString()??"").Trim('{','}'),guid,StringComparison.OrdinalIgnoreCase))return root+"\\"+n;}return null;}
    private static async Task<bool> PingDfAsync(string host,int mtu,CancellationToken token){var r=await RunAsync("ping.exe",$"-n 2 -w 1200 -f -l {mtu-28} {host}",token,true);return r.ExitCode==0 && r.Output.Contains("TTL=",StringComparison.OrdinalIgnoreCase);}
    private static async Task RestartExplorerAsync(CancellationToken token)
    {
        await RunAsync("taskkill.exe", "/F /IM explorer.exe", token, true);
        await Task.Delay(250, token);
        string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        using var _ = Process.Start(new ProcessStartInfo(explorerExe) { UseShellExecute = true });
    }


}
