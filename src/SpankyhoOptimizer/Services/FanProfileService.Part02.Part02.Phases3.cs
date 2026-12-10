using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    private static bool TryReadAgentVersionPhase(string path, out string version)
    {
        version = string.Empty;
        try
        {
            using var stream = new FileStream(path, FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > MaxAgentVersionBytes)
                return false;
            Span<byte> data = stackalloc byte[MaxAgentVersionBytes + 1];
            int count = 0;
            while (count < data.Length)
            {
                int read = stream.Read(data[count..]);
                if (read == 0) break;
                count += read;
            }
            if (count == 0 || count > MaxAgentVersionBytes)
                return false;
            for (int i = 0; i < count; i++)
                if (data[i] != '.' && (data[i] < '0' || data[i] > '9'))
                    return false;
            string text = System.Text.Encoding.ASCII.GetString(data[..count]);
            if (!Version.TryParse(text, out Version? parsed) ||
                parsed.ToString() != text)
                return false;
            version = text;
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.Security.SecurityException)
        {
            return false;
        }
    }
}

