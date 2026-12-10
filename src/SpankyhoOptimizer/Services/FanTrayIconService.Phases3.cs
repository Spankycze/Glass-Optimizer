using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{

    private (bool WarningOwned, bool ErrorOwned, IntPtr WarningIcon, IntPtr ErrorIcon) FanTrayBrandIconsPhase()
    {
        IntPtr warningBrand = LoadBrandedStatusIcon("TrayWarning.ico");
        IntPtr errorBrand = LoadBrandedStatusIcon("TrayError.ico");
        bool warningOwned = warningBrand != IntPtr.Zero;
        bool errorOwned = errorBrand != IntPtr.Zero;
        IntPtr warningIcon = warningOwned ? warningBrand : LoadIconW(IntPtr.Zero, (IntPtr)IdiWarning);
        IntPtr errorIcon = errorOwned ? errorBrand : LoadIconW(IntPtr.Zero, (IntPtr)IdiError);
        return (warningOwned, errorOwned, warningIcon, errorIcon);
    }
}

