using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class UnelevatedProcessRunner
{

    private static void DrainLinesPhase(StringBuilder pending, StringBuilder output, Action<string>? onOutput, bool includePartial, int start)
    {
        pending.Remove(0, start);

        if (!includePartial || pending.Length == 0) return;
        EmitLine(pending, 0, pending.Length, output, onOutput);
        pending.Clear();
    }
}
