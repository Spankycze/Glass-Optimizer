using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBatchScope : IDisposable
{

    private static bool TryReadDwordFromKeyPhase(RegistryKey? key, string valueName, out long value)
    {
        value = 0;
        if (key is null) return false;
        try
        {
            bool refAdded = false;
            try
            {
                key.Handle.DangerousAddRef(ref refAdded);
                if (RustNativeCore.TryRegBatchReadDwordHandle(key.Handle.DangerousGetHandle(), valueName, out bool found, out value))
                    return found;
            }
            finally
            {
                if (refAdded) key.Handle.DangerousRelease();
            }

            object? raw = key.GetValue(valueName);
            if (raw is null || key.GetValueKind(valueName) != RegistryValueKind.DWord)
                return false;
            value = raw switch
            {
                int i => i,
                uint u => u,
                long l => l,
                _ => Convert.ToInt64(raw)
            };
            return true;
        }
        catch
        {
            return false;
        }
    }
}

