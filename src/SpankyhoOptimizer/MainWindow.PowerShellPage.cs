using System;
using SpankyhoOptimizer.Services;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Task BuildPowerShellPageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        var actions = new Microsoft.UI.Xaml.Controls.StackPanel
        {
            Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
            Spacing = 8
        };
        actions.Children.Add(QuickButton("PowerShell 7", OpenPowerShell7Async));

        FrameworkElement hero = BuildModernSectionHero(
            "powershell",
            "Titus PowerShell",
            "Chris Titus PowerShell profil pro PowerShell 7. Pouze ověřený profil, bez doplňkových shell nástrojů.",
            "TERMINAL",
            "ChrisTitusTech • powershell-profile",
            actions);

        ContentStack.Children.Add(hero);
        BuildPowerShellCenterExtras(token);
        return Task.CompletedTask;
    }

    private Task OpenPowerShell7Async()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
        if (!File.Exists(path))
            throw new FileNotFoundException("PowerShell 7 není nainstalovaný.", path);

        if (!ProcessRunner.StartDetached(path, useShellExecute: true))
            throw new InvalidOperationException("PowerShell 7 se nepodařilo spustit.");
        return Task.CompletedTask;
    }
}
