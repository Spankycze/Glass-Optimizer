using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class ContextMenuNativeActions
{

    private static void CopyUnicodePhase(byte[] data, IntPtr allocation, bool owned, bool opened, IntPtr clipboardOwner)
    {
        try
        {
            if (clipboardOwner == IntPtr.Zero) throw new IOException("Nelze vytvořit vlastníka schránky.");
            IntPtr pointer = GlobalLock(allocation);
            if (pointer == IntPtr.Zero) throw new IOException("GlobalLock selhal.");
            try { Marshal.Copy(data, 0, pointer, data.Length); }
            finally { GlobalUnlock(allocation); }
            for (int retry = 0; retry < 5 && !(opened = OpenClipboard(clipboardOwner)); retry++)
                Thread.Sleep(25);
            if (!opened) throw new IOException("Schránka je právě obsazená.");
            if (!EmptyClipboard()) throw new IOException("Nelze vyprázdnit schránku.");
            if (SetClipboardData(13, allocation) == IntPtr.Zero) // CF_UNICODETEXT
                throw new IOException("Nelze zapsat text do schránky.");
            owned = false; // system now owns allocation
        }
        finally
        {
            if (opened) _ = CloseClipboard();
            if (owned) _ = GlobalFree(allocation);
            if (clipboardOwner != IntPtr.Zero) _ = DestroyWindow(clipboardOwner);
        }
    }
}
