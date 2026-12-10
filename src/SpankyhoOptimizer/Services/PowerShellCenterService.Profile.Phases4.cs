using System.Text;
using System.IO;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    public static string RunProfileIdempotencySmokePhase()
    {
        string profile = PowerShell7ProfilePath;
        bool existed = File.Exists(profile);
        string original = existed ? File.ReadAllText(profile) : string.Empty;
        var options = new PsReadLineProfileOptions(
            "Windows", "History", "ListView", 10000,
            true, true, true, true, true);
        try
        {
            ApplyPsReadLineProfile(options);
            string first = File.ReadAllText(profile);
            ApplyPsReadLineProfile(options);
            string second = File.ReadAllText(profile);
            if (!string.Equals(first, second, StringComparison.Ordinal))
                throw new InvalidOperationException("Opakované použití stejného PowerShell profilu změnilo obsah.");
            return "SHELL_SETUP_IDEMPOTENCY_SMOKE_OK bytes=" + Encoding.UTF8.GetByteCount(second);
        }
        finally
        {
            try
            {
                if (existed)
                    File.WriteAllText(profile, original, new UTF8Encoding(false));
                else if (File.Exists(profile))
                    File.Delete(profile);
            }
            catch (Exception ex)
            {
                LogService.Error("shell", "Idempotency smoke profile restore failed", ex);
            }
        }
    }
}

