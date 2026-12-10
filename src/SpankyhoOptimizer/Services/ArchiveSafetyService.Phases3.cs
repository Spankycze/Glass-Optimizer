using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ArchiveSafetyService
{

    private static void ValidateExtractedTreeManagedPhase(string root)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        // Never use AllDirectories here: it can follow junctions or symlinked
        // directories before the caller has a chance to reject them.
        var pending = new System.Collections.Generic.Stack<string>();
        pending.Push(Path.GetFullPath(root));
        long total = 0;
        int count = 0;
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Rozbalený balík obsahuje přesměrovanou složku.");
            foreach (string directory in Directory.EnumerateDirectories(current, "*", SearchOption.TopDirectoryOnly))
            {
                string path = Path.GetFullPath(directory);
                if (!path.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Rozbalená složka odkazuje mimo cílový adresář.");
                if (++count > 30000)
                    throw new InvalidDataException("Rozbalený balík obsahuje příliš mnoho položek.");
                pending.Push(path);
            }
            foreach (string file in Directory.EnumerateFiles(current, "*", SearchOption.TopDirectoryOnly))
            {
                string full = Path.GetFullPath(file);
                if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) ||
                    (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Rozbalený soubor obsahuje nepovolený odkaz.");
                if (++count > 30000)
                    throw new InvalidDataException("Rozbalený balík obsahuje příliš mnoho položek.");
                total += new FileInfo(full).Length;
                if (total > 12L * 1024 * 1024 * 1024)
                    throw new InvalidDataException("Rozbalený balík překročil limit 12 GB.");
            }
        }
    }
}

