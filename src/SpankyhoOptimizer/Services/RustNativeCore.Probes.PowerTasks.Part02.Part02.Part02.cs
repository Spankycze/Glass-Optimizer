using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    public static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlBatch(

        IReadOnlyList<string> paths)

    {
        var (encodeFailed, encoded, names) = TryGetTaskXmlEncodePhase(paths);
        if (encodeFailed) return null;
        return TryGetTaskXmlRowsPhase(paths, encoded, names);
    }

    internal static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledBatchChecked(

        IReadOnlyList<(string Path, bool Enabled)> changes,

        CancellationToken token)

    {
        var (encodeFailed, names, wanted, cancelBox, capacity) = TrySetTaskEnabledEncodePhase(changes);
        if (encodeFailed) return null;
        return TrySetTaskEnabledInvokePhase(changes, token, names, wanted, cancelBox, capacity);
    }
}
