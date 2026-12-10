using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class CursorCommunityPackService
{

    private static List<(string Role, string Path)> ResolveValidatedRolesPhase(string folder)
    {
        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string ini = Path.Combine(folder, "pack.ini");
        var values = ReadIni(ini);
        var result = new List<(string Role, string Path)>();
        foreach (string role in Roles)
        {
            string? file = Get(values, role);
            if (string.IsNullOrWhiteSpace(file)) continue;

            if (Path.IsPathRooted(file) || file.IndexOf(':') >= 0 ||
                file.IndexOf('\0') >= 0)
                throw new InvalidDataException($"Kurzor {role} odkazuje na neplatnou cestu.");
            string full = Path.GetFullPath(Path.Combine(folder, file));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Kurzor {role} odkazuje mimo balíček.");
            if (!File.Exists(full))
                throw new FileNotFoundException($"Chybí kurzor {role} v balíčku.", full);
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Kurzor {role} odkazuje na symbolický odkaz.");
            // Also prevent traversal through a symlinked directory.
            string? directory = Path.GetDirectoryName(full);
            while (directory != null &&
                   directory.Length >= root.TrimEnd(Path.DirectorySeparatorChar).Length)
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException($"Kurzor {role} používá přesměrovanou složku.");
                if (string.Equals(directory, root.TrimEnd(Path.DirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase)) break;
                directory = Path.GetDirectoryName(directory);
            }
            result.Add((role, full));
        }
        if (result.Count == 0)
            throw new InvalidDataException("Balíček neobsahuje žádné platné role kurzorů.");
        return result;
    }
}

