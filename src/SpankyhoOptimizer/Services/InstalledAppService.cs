using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public enum DebloatRisk { Safe, Optional, Advanced, Protected }
public enum DebloatCategory { MicrosoftExtras, Media, Gaming, Communication, Tools, ThirdParty, System }

public sealed record InstalledAppInfo(string PackageName, string PackageFullName, string FamilyName,
    string DisplayName, string Publisher, string? LogoPath, bool Recommended, DebloatCategory Category,
    DebloatRisk Risk, bool Protected, string Reason)
{
    public string RiskLabel => Risk switch { DebloatRisk.Safe => "Safe", DebloatRisk.Optional => "Optional", DebloatRisk.Advanced => "Advanced", _ => "Protected" };
    public string CategoryLabel => Category switch
    {
        DebloatCategory.MicrosoftExtras => "Microsoft Extras",
        DebloatCategory.Media => "Média",
        DebloatCategory.Gaming => "Gaming",
        DebloatCategory.Communication => "Komunikace",
        DebloatCategory.Tools => "Nástroje",
        DebloatCategory.ThirdParty => "Third-party",
        _ => "Systém"
    };
}

public static partial class InstalledAppService
{
    private static readonly object CacheLock = new();

    private const string PersistentSummaryKey = "installed-apps-summary-v2";

    private const string PersistentLogoMapKey = "installed-app-logo-map-v1";

    private const string AppModelRepositoryPackages =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private static readonly TimeSpan PersistentSummaryTtl = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan DisplaySummaryTtl = TimeSpan.FromHours(2);

    private static readonly TimeSpan PersistentLogoMapTtl = TimeSpan.FromDays(7);

    private static InstalledAppInfo[]? _summaryCache;

    private static IReadOnlyList<InstalledAppInfo>? _detailCache;

    private static DateTime _summaryCacheAt;

    private static DateTime _detailCacheAt;

    private static Task<IReadOnlyList<InstalledAppInfo>>? _summaryFlight;

    private static Task<IReadOnlyList<InstalledAppInfo>>? _detailFlight;

    private static int _inventoryGeneration;

    private static int _summaryJoinDetailCount;

    private static bool _summaryNeedsBackgroundRefresh;

    internal static int SummaryJoinDetailCountForSmoke => Volatile.Read(ref _summaryJoinDetailCount);

    private static readonly FrozenSet<string> RecommendedNames = new[]
    {
        "Clipchamp.Clipchamp", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.GetHelp",
        "Microsoft.Getstarted", "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.People", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps", "Microsoft.PowerAutomateDesktop",
        "Microsoft.ZuneVideo", "MSTeams", "Microsoft.Windows.DevHome"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly BoundedLruCache<string, string?> LogoPathCache = new(128, StringComparer.OrdinalIgnoreCase);

    private static readonly object PersistentLogoMapLock = new();

    private static Dictionary<string, string?>? _persistentLogoMapMemory;

    private static readonly string[] ProtectedNames =
    {
        "Microsoft.WindowsStore", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI",
        "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.AAD.BrokerPlugin", "Microsoft.AccountsControl", "Microsoft.LockApp",
        "Microsoft.Windows.CloudExperienceHost", "Microsoft.Windows.Search", "Microsoft.WindowsAppRuntime",
        "MicrosoftWindows.Client.CBS", "MicrosoftWindows.Client.Core", "MicrosoftWindows.Client.FileExp",
        "Microsoft.Win32WebViewHost", "Microsoft.WindowsAppRuntime.CBS"
    };

    private static readonly string[] ProtectedNamePrefixes =
        Array.ConvertAll(ProtectedNames, name => name + ".");

    // Shared protection rule for the catalog, user request and privileged
    // worker. Cached UI metadata must never be the sole protection boundary.

    internal static bool IsProtectedPackageName(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName)) return false;
        for (int i = 0; i < ProtectedNames.Length; i++)
        {
            if (packageName.Equals(ProtectedNames[i], StringComparison.OrdinalIgnoreCase) ||
                packageName.StartsWith(ProtectedNamePrefixes[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private const int MetadataReaders = 6;
}
