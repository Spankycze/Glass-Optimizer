using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunFreshStartupBatchAdmissionSmokePhase()
    {
        Def app = ResolveDefinition("discord");
        var task = new StartupEntry("task|\\Discord", "discord client",
            "discord.exe", Microsoft.Win32.RegistryHive.CurrentUser,
            "", true, "Task Scheduler", @"C:\Apps\discord.exe",
            "ScheduledTask", "\\Discord");
        var folder = task with
        {
            Id = "folder|discord", SourceKind = "StartupFolder",
            RunPath = @"C:\Startup", SourceId = @"C:\Startup\discord.exe"
        };
        return HasExactFreshStartupBatch(app, new[] { task },
                    new[] { task }) &&
            HasExactFreshStartupBatch(app, new[] { folder },
                    new[] { folder }) &&
            !HasExactFreshStartupBatch(app, new[] { task },
                new[] { task with { Command = "other.exe" } }) &&
            !HasExactFreshStartupBatch(app, new[] { folder },
                new[] { folder with { SourceId = @"C:\Other\discord.exe" } });
    }
}
