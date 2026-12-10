using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    private static bool TryDecodeValuePhase(int kind, string cell, out object? value)
    {
        value = null;
        switch (kind)
        {
            case 1:
            case 2:
                value = DecodeCell(cell) ?? string.Empty;
                return true;
            // SYMBOLIC_LINK_VALUE nese cíl odkazu, ale RegistryKey.GetValue ho
            // vrací jako null, tedy žádnou hodnotu. Hex text by se tvářil jako
            // načtený obsah a srovnání nebo rollback by počítal s daty, která
            // .NET nikdy nedá.
            case 6:
                return true;
            case 7:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<string>(); return true; }
                string[] parts = SplitMultiCell(cell);
                var texts = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    texts[i] = DecodeCell(parts[i]) ?? string.Empty;
                value = texts;
                return true;
            // An `x` cell under an integer kind means the stored byte count
            // contradicted the declared type, so refuse instead of padding.
            // The core writes the raw unsigned bit pattern, while the managed
            // reader hands a DWORD back as Int32, so a value at or above 2^31
            // - such as the 0xFFFFFFFF a flag or a color often stores - has to
            // arrive through the unsigned parse and wrap like the runtime does.
            // Parsing it signed would refuse the whole key instead.
            case 4:
                if (!uint.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out uint dword))
                    return false;
                value = unchecked((int)dword);
                return true;
            case 11:
                if (!ulong.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong qword))
                    return false;
                value = unchecked((long)qword);
                return true;
            default:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<byte>(); return true; }
                if (cell.Length > 1 && cell[0] == 'x' &&
                    TryHexBytes(cell[1..], out byte[] raw))
                {
                    value = raw;
                    return true;
                }
                value = DecodeCell(cell);
                return value is not null;
        }
    }
}

