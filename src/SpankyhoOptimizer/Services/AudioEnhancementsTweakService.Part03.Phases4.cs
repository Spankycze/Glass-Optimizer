using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static (List<T> Pending, Exception? FirstFailure, bool Cancelled)
        ExecuteRestoreWithPendingPhase<T>(IReadOnlyList<T> entries,
            CancellationToken token, Action<T> restoreEntry)
    {
        var pending = new List<T>();
        Exception? firstFailure = null;
        for (int i = 0; i < entries.Count; i++)
        {
            if (token.IsCancellationRequested)
            {
                for (; i < entries.Count; i++) pending.Add(entries[i]);
                return (pending, firstFailure, true);
            }
            try { restoreEntry(entries[i]); }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Cancellation can occur inside the endpoint operation: retain
                // this endpoint and all entries not yet attempted.
                for (; i < entries.Count; i++) pending.Add(entries[i]);
                return (pending, firstFailure, true);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or
                System.Security.SecurityException or IOException or InvalidOperationException or
                ArgumentException or FormatException or OverflowException or
                System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Vendor property/type/read errors must not erase other
                // endpoints from the durable rollback journal.
                firstFailure ??= ex;
                pending.Add(entries[i]);
            }
        }
        return (pending, firstFailure, false);
    }
}

