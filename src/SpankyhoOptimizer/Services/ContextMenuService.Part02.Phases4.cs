using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ContextMenuService
{

    private static IReadOnlyList<ContextHandlerInfo> GetHandlersPhase()
    {
        var list = new List<ContextHandlerInfo>();
        IReadOnlyList<RustNativeCore.ContextMenuHandlerRow>? native =
            RustNativeCore.TryGetContextMenuHandlers();
        if (native is not null)
        {
            string[] locations = { "Soubory", "Složky", "Pozadí složky" };
            foreach (RustNativeCore.ContextMenuHandlerRow row in native)
                list.Add(new ContextHandlerInfo(row.Name, row.Clsid, locations[row.Location], row.Enabled));
        }
        else
        {
            var roots = new[]
            {
                (Registry.ClassesRoot, @"*\shellex\ContextMenuHandlers", "Soubory"),
                (Registry.ClassesRoot, @"Directory\shellex\ContextMenuHandlers", "Složky"),
                (Registry.ClassesRoot, @"Directory\Background\shellex\ContextMenuHandlers", "Pozadí složky")
            };
            using var blocked = Registry.CurrentUser.OpenSubKey(BlockedPath);
            foreach (var root in roots)
            {
                using var parent = root.Item1.OpenSubKey(root.Item2);
                if (parent == null) continue;
                foreach (string name in parent.GetSubKeyNames())
                {
                    using var k = parent.OpenSubKey(name);
                    string clsid = (k?.GetValue(null)?.ToString() ?? name).Trim();
                    if (!clsid.StartsWith('{')) continue;
                    bool enabled = blocked?.GetValue(clsid) == null;
                    list.Add(new ContextHandlerInfo(name, clsid, root.Item3, enabled));
                }
            }
        }
        // Deduplikace a řazení podle aktuální kultury zůstávají v prezentované vrstvě.
        return (IReadOnlyList<ContextHandlerInfo>)list.GroupBy(x => x.Clsid, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(x => x.Name).ToList();
    }
}

