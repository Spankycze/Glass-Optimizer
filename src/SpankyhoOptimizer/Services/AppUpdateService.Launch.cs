using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    public static Process LaunchInstallerForUpdate(
        string path, string? expectedSha256 = null, bool silent = false, int updateSourcePid = 0)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Update installer nebyl nalezen.", path);
        string fullPath = Path.GetFullPath(path);
        string trustedRoot = Path.GetFullPath(UpdatesRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(trustedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Update installer není v důvěryhodné složce aktualizací.");
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            using var stream = File.OpenRead(fullPath);
            string actual = Convert.ToHexString(SHA256.HashData(stream));
            if (!actual.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    "SHA-256 staženého installeru se před spuštěním změnil; aktualizace byla zablokována.");
        }
        // Instalátor z tohoto PID odvozuje, které proces má před úklidem nechat
        // doběhnout. Popup pouštěný na pozadí čeká na instalátor, takže vlastní
        // identita by zaručeně znamenala zbytečných 2,5 s a následné zabití.
        int sourcePid = updateSourcePid > 0 ? updateSourcePid : Environment.ProcessId;
        string arguments = silent
            ? "--silent-install --update-from " + sourcePid
            : "--update-from " + sourcePid;
        var info = new ProcessStartInfo(fullPath, arguments)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory
        };
        var started = Process.Start(info);
        if (started == null)
            throw new InvalidOperationException("Update installer se nepodařilo spustit.");
        return started;
    }

    public static bool IsSuccessfulInstallerExitCode(int code) => code == 0 || code == 1641 || code == 3010;
}
