using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class ContextMenuNativeActions
{

    internal static bool TryHandlePhase(string[] args, string verb)
    {
        try
        {
            switch (verb)
            {
                case "--context-copy-path":
                    RequireTarget(args);
                    CopyUnicode(args[1]);
                    break;
                case "--context-new-file":
                    RequireTarget(args);
                    CreateEmptyFile(args[1]);
                    break;
                case "--context-sha256":
                    RequireTarget(args);
                    string hash = HashFile(args[1]);
                    CopyUnicode(hash);
                    _ = MessageBoxW(IntPtr.Zero, "SHA-256:\n" + hash + "\n\nHash byl zkopírován do schránky.",
                        "Spankyho Optimizer – SHA-256", 0x40);
                    break;
                case "--context-admin-terminal":
                    RequireTarget(args);
                    LaunchElevated("wt.exe", "-d \"" + Path.GetFullPath(args[1]) + "\"", args[1]);
                    break;
                case "--context-admin-powershell":
                    RequireTarget(args);
                    string ps7 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
                    if (!File.Exists(ps7))
                        throw new FileNotFoundException("PowerShell 7 nebyl nalezen.", ps7);
                    LaunchElevated(ps7, "-NoExit -NoProfile", args[1]);
                    break;
                case "--context-advanced-startup":
                    if (MessageBoxW(IntPtr.Zero,
                        "Opravdu chceš nyní restartovat Windows do pokročilého spuštění?",
                        "Spankyho Optimizer – Pokročilé spuštění", 0x24) == 6)
                    {
                        using Process? _ = Process.Start(new ProcessStartInfo(
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "shutdown.exe"),
                            "/r /o /t 0")
                        { UseShellExecute = false, CreateNoWindow = true });
                    }
                    break;
                case "--context-action-smoke":
                    RunSmoke();
                    break;
                default:
                    throw new ArgumentException("Neznámá kontextová akce.");
            }
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            if (args[0].Equals("--context-action-smoke", StringComparison.OrdinalIgnoreCase))
                Console.Error.WriteLine(ex);
            else
                _ = MessageBoxW(IntPtr.Zero, ex.Message, "Spankyho Optimizer – chyba", 0x10);
        }
        return true;
    }
}
