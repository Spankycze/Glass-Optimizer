using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    public static void EnsureStartupAgentRegisteredPhase()
    {
        try
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await EnsureStartupAgentRegisteredCoreAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogService.Error("lianli", "Fan startup registration worker failed", ex);
                }
                finally
                {
                    Volatile.Write(ref _startupRegistrationCheckRunning, 0);
                }
            });
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _startupRegistrationCheckRunning, 0);
            LogService.Error("lianli", "Fan startup registration dispatch failed", ex);
        }
    }
}
