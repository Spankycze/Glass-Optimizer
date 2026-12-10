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

    /// <summary>

    /// Reads Enabled, the running state and both scheduler run times for a batch of

    /// task paths through one `Schedule.Service` connection, caching each folder the

    /// first time it is addressed. `status` is zero for a task that answered and the

    /// raw HRESULT for one that did not, so the caller keeps its own

    /// absent-versus-refused predicate; `nextDate` and `lastDate` are the OLE `DATE`

    /// values unchanged, which is what the COM binder handed the managed reader.

    /// A null answer means no verdict at all: an older core, an unusable batch or a

    /// scheduler the native reader could not reach.

    /// </summary>

    public static IReadOnlyList<(int Status, bool Enabled, bool Running, double NextDate, double LastDate)>?

        TryGetTaskRuntimeBatch(IReadOnlyList<string> paths)

    {

        if (!IsAvailable || Version < TaskRuntimeAbi || paths is not { Count: > 0 } ||

            paths.Count > 4096)

            return null;


        var encoded = new List<byte>();

        foreach (string path in paths)

        {

            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;

            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));

        }

        if (encoded.Count > 4096 * 261 * 2) return null;


        return TryGetTaskRuntimeBatchInvokePhase(encoded, paths);
    }

}
