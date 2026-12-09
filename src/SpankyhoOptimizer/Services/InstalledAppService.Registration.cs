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

public static partial class InstalledAppService
{
    internal static RustNativeCore.InstalledPackageRow? FindRegisteredPackage(
        string packageFullName, bool allUsers, bool includeDetails = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(packageFullName);
        if (RustNativeCore.TryFindInstalledPackage(
                packageFullName, allUsers, includeDetails, out var nativePackage))
            return nativePackage;

        var pm = new PackageManager();
        try
        {
            Package? package = allUsers
                ? pm.FindPackage(packageFullName)
                : pm.FindPackageForUser(string.Empty, packageFullName);
            if (package is null) return null;
            string name = package.Id.Name;
            bool framework = package.IsFramework;
            bool resource = !framework && package.IsResourcePackage;
            string? root = includeDetails ? TryInstalledRoot(package, packageFullName) : null;
            string? logo = includeDetails ? TryPackageLogoRelativePath(package) : null;
            return new RustNativeCore.InstalledPackageRow(name, framework, resource, root, logo);
        }
        catch (ArgumentException)
        {
            // The deployment API rejects a malformed identity instead of
            // returning no match, which is the verdict the caller expects.
            return null;
        }
    }

    internal static bool IsPackageRegistered(string packageFullName, bool allUsers)
    {
        // All-users removal requires all-users read-back at both worker and
        // caller boundaries. A failed query is not proof of removal.
        if (string.IsNullOrWhiteSpace(packageFullName))
            throw new ArgumentException("Identita balíčku nesmí být prázdná.", nameof(packageFullName));
        return FindRegisteredPackage(packageFullName, allUsers) != null;
    }

    // A journal row carries the package identity only, and an uninstalled
    // package is by definition absent from the inventory, so the undo path
    // rebuilds the fields the removal guard reads. The verdicts are the same
    // expressions the inventory uses; only the display name comes from the log.

    internal static InstalledAppInfo RestoreTarget(string packageFullName, string? displayName)
    {
        int separator = packageFullName.IndexOf('_');
        string name = separator > 0 ? packageFullName[..separator] : packageFullName;
        bool protectedApp = IsProtectedPackageName(name);
        bool recommended = !protectedApp && RecommendedNames.Contains(name);
        DebloatRisk risk = protectedApp ? DebloatRisk.Protected
            : recommended ? DebloatRisk.Safe
            : IsMicrosoftPackageName(name) ? DebloatRisk.Advanced
            : DebloatRisk.Optional;
        return new InstalledAppInfo(name, packageFullName, string.Empty,
            string.IsNullOrWhiteSpace(displayName) ? name : displayName!,
            string.Empty, null, recommended, Classify(name, protectedApp), risk, protectedApp,
            "Záznam o odebrání v Centrum obnovy.");
    }

    public static Task<bool> IsPackageInstalledAsync(
        string packageFullName, CancellationToken token = default, bool allUsers = false)
    {
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return IsPackageRegistered(packageFullName, allUsers);
        }, token);
    }
}
