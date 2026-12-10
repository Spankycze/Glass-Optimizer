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


    /// <summary>

    /// Reads one task definition through the typed `IRegisteredTask::Xml` slot, so a

    /// guard or restore comparison no longer needs a `schtasks` process or a COM

    /// binder lookup. The definition travels as UTF-16 and is handed back unchanged.

    /// A true result is an answer: `xml` set, or `hresult` carrying the scheduler's

    /// own refusal, which the caller classifies with its existing

    /// absent-versus-unreadable predicate. False means no verdict, so the caller must

    /// still run its managed COM path instead of reading an empty result as absence.

    /// </summary>


    /// <summary>

    /// Reads a batch of task definitions over one `Schedule.Service` connection,

    /// caching each folder the first time it is addressed. The guard reads a Logon

    /// and a Boot definition back to back and re-checks both before every

    /// destructive step, so each pair used to pay two full scheduler handshakes.

    /// `hresult` is the scheduler's own refusal for a name it would not read and

    /// `noVerdict` marks a name this reader will not judge, which the caller reads

    /// on its own; a null answer means the whole batch has no verdict.

    /// </summary>


    /// <summary>

    /// Applies a batch of <c>Enabled</c> changes through one scheduler connection and

    /// answers what the managed enable loop does with each item: applied, already in

    /// the requested state and therefore never written, absent, refused with its

    /// HRESULT, written but not confirmed, cancelled at that item, or a change the

    /// rollback could not re-open. Rows stop where the batch stopped and rollback

    /// rows follow in the order the managed rollback loop reports them, so the caller

    /// rebuilds its error list unchanged. A null answer is no verdict at all — an

    /// older core, an unusable batch or a scheduler the native reader could not

    /// reach — which leaves the managed COM path to raise its own exception.

    /// </summary>


}

