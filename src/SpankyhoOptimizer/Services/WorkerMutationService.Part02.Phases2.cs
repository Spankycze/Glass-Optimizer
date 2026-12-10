using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerMutationService
{

    public static async Task<WorkerAck> RestorePackageAsyncPhase(CancellationToken token, string fullName, RustNativeCore.InstalledPackageRow? staged)
    {
        if (staged is not { } package || package.IsFramework || package.IsResourcePackage ||
            InstalledAppService.IsProtectedPackageName(package.Name))
            throw new InvalidOperationException(
                "Balík už Windows nedrží lokálně; obnovit ho může jen Microsoft Store.");
        string? root = package.InstalledRoot;
        string manifest = string.IsNullOrWhiteSpace(root) ? string.Empty : Path.Combine(root, "AppxManifest.xml");
        if (manifest.Length == 0 || !File.Exists(manifest))
            throw new InvalidOperationException(
                "Manifest balíčku už na disku není; obnovit ho může jen Microsoft Store.");
        var pm = new PackageManager();
        // The projection has no single-argument registration: it asks for the
        // manifest, the dependency URIs and the deployment flags. Every
        // dependency of a package Windows still stages is already registered,
        // so an empty list is the accurate answer, not a shortcut.
        var deployment = await pm.AddPackageAsync(new Uri(manifest), Array.Empty<Uri>(), DeploymentOptions.None)
            .AsTask(token).ConfigureAwait(false);
        if (deployment.ExtendedErrorCode != null)
            throw new InvalidOperationException(deployment.ErrorText ?? deployment.ExtendedErrorCode.Message);
        if (!InstalledAppService.IsPackageRegistered(fullName, allUsers: false))
            throw new InvalidOperationException("Read-back balík stále nevidí jako obnovený.");
        return new WorkerAck();
    }
}
