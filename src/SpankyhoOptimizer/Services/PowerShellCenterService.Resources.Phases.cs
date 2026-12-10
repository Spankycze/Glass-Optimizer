using System.Text.RegularExpressions;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private static async Task<string?> TryGetReadyPSResourceGetVersionAsyncPhase(CancellationToken token, string moduleName, string[]? paths, Version? expectedVersion)
    {
        try
        {
            foreach (string root in paths)
            {
                token.ThrowIfCancellationRequested();
                string moduleDirectory = Path.Combine(root, moduleName);
                if (!Directory.Exists(moduleDirectory)) continue;
                foreach (string child in Directory.EnumerateDirectories(moduleDirectory))
                {
                    token.ThrowIfCancellationRequested();
                    string manifest = Path.Combine(child, moduleName + ".psd1");
                    if (!Version.TryParse(Path.GetFileName(child), out Version? directoryVersion) ||
                        directoryVersion != expectedVersion || !File.Exists(manifest)) continue;
                    return await ModuleManifestExportsCommandAsync(manifest, "Install-PSResource", token)
                        .ConfigureAwait(false) ? expectedVersion.ToString() : null;
                }

                string unversioned = Path.Combine(moduleDirectory, moduleName + ".psd1");
                if (!File.Exists(unversioned) ||
                    !Version.TryParse(ReadDeclaredModuleVersion(unversioned), out Version? declaredVersion) ||
                    declaredVersion != expectedVersion) continue;
                return await ModuleManifestExportsCommandAsync(unversioned, "Install-PSResource", token)
                    .ConfigureAwait(false) ? expectedVersion.ToString() : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }
}
