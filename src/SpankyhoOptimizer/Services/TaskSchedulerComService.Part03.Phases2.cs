using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    internal static bool RunTaskMissingVsUnreadable190SmokePhase()
    {
        int released = 0, deletes = 0;
        object existing = new();
        if (DeleteRegisteredTaskIfPresent(
                () => throw new System.IO.FileNotFoundException("synthetic absent task"),
                () => deletes++, _ => released++) ||
            deletes != 0 || released != 0)
            return false;
        bool denied = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => throw new UnauthorizedAccessException("synthetic task ACL denial"),
                () => deletes++, _ => released++);
        }
        catch (UnauthorizedAccessException) { denied = true; }
        if (!denied || deletes != 0 || released != 0)
            return false;
        if (!DeleteRegisteredTaskIfPresent(
                () => existing, () => deletes++, _ => released++) ||
            deletes != 1 || released != 1)
            return false;
        // The inventory read and the destructive decision use deliberately different
        // sets, and this is the place that pins the split down: the generic
        // ERROR_NOT_FOUND / SCHED_E_TASK_NOT_FOUND answers may only drop a row from the
        // inventory, never authorize a removal. Access denied stays outside both.
        const int errorNotFound = unchecked((int)0x80070490);      // ERROR_NOT_FOUND
        const int schedTaskNotFound = unchecked((int)0x80041325);  // SCHED_E_TASK_NOT_FOUND
        const int accessDenied = unchecked((int)0x80070005);
        // CA2201: the COMException objects below are never raised at a caller - they are
        // the synthetic scheduler answer this compiled check classifies, exactly like the
        // UnauthorizedAccessException cases above.
#pragma warning disable CA2201
        if (!IsMissingTaskError(errorNotFound) || !IsMissingTaskError(schedTaskNotFound) ||
            IsProvablyAbsentTaskError(errorNotFound) ||
            IsProvablyAbsentTaskError(schedTaskNotFound) ||
            IsProvablyAbsentTaskError(accessDenied) ||
            IsKnownAbsentTaskException(new COMException(null, errorNotFound)) ||
            IsKnownAbsentTaskException(new COMException(null, schedTaskNotFound)))
            return false;
        // A refusal the delete path cannot prove must surface both from the lookup and
        // from the removal itself, and must never read as "already gone".
        bool lookupRefused = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => throw new COMException("synthetic generic not-found", errorNotFound),
                () => deletes++, _ => released++);
        }
        catch (COMException) { lookupRefused = true; }
        bool deleteRefused = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => new object(),
                () => throw new COMException("synthetic generic not-found", errorNotFound),
                _ => released++);
        }
        catch (COMException) { deleteRefused = true; }
#pragma warning restore CA2201
        if (!lookupRefused || !deleteRefused || deletes != 1 || released != 2)
            return false;
        // Real COM HRESULT classification is separately tested with
        // synthetic COMException objects in CoreTests, not in Release code.
        return !IsMissingTaskError(accessDenied) &&
               IsMissingTaskError(unchecked((int)0x8004130F)) &&
               IsKnownAbsentTaskException(new System.IO.FileNotFoundException()) &&
               !IsKnownAbsentTaskException(new UnauthorizedAccessException());
    }
}

