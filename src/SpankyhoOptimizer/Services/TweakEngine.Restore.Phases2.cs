using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{

    private static async Task RestoreIntentsLoopAsync(
        RestoreIntent[] intents, List<string> errors, CancellationToken token)
    {
        foreach (RestoreIntent intent in intents)
        {
            token.ThrowIfCancellationRequested();
            if (!await RestoreSingleIntentAsync(intent, errors, token))
                break;
        }
    }
}

