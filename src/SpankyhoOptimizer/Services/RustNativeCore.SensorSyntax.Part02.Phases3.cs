using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryExtractPathCandidatesPhase(
        string? pathEnv,
        string fileName,
        out List<string> candidates)
    {
        candidates = new List<string>();
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[4096];
            nint written = spanky_ps_extract_path_candidates_utf8(
                pathEnv,
                fileName,
                buffer,
                (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 512 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_extract_path_candidates_utf8(
                    pathEnv,
                    fileName,
                    buffer,
                    (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            if (written > 0)
            {
                string joined = Encoding.UTF8.GetString(buffer, 0, (int)written);
                foreach (string line in joined.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    candidates.Add(line);
            }
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

