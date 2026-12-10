using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record CommunityCursorPack(
    string Id, string Name, string Category, string Author, string License, string Url, string Folder)
{
    private static readonly ConditionalWeakTable<CommunityCursorPack, Lazy<int>> AnimatedRoleCounts = new();

    public int AnimatedRoleCount => AnimatedRoleCounts.GetValue(this, static pack =>
    {
        string folder = pack.Folder;
        return new Lazy<int>(() =>
            Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.ani").Count() : 0);
    }).Value;

    public bool IsAnimated => AnimatedRoleCount > 0;

}

public static partial class CursorCommunityPackService
{
    private const string CursorKeyPath = @"Control Panel\Cursors";
    private const string AppKeyPath = @"Software\SpankyhoOptimizer\Cursor";
    private const uint SpiSetCursors = 0x0057;

    private static string PersistentRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer",
        "Cursors",
        "Community");

    private static readonly string[] Roles =
    {
        "Arrow","Help","AppStarting","Wait","Crosshair","IBeam","NWPen","No",
        "SizeNS","SizeWE","SizeNWSE","SizeNESW","SizeAll","UpArrow","Hand","Pin","Person"
    };

    private static readonly HashSet<string> CuratedExtraPackIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "modern-inverted", "glass-glow", "vision-black", "nailong", "clawd",
        "openzone-black", "openzone-white"
    };

    private static readonly Lazy<CommunityCursorPack[]> BundledPacks = new(LoadBundledPacksCore, true);

    public static IReadOnlyList<CommunityCursorPack> LoadBundledPacks() => BundledPacks.Value;

    private static CommunityCursorPack[] LoadBundledPacksCore()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "Assets", "Tools", "CursorsCommunity", "Packs");
        if (!Directory.Exists(root)) return Array.Empty<CommunityCursorPack>();

        var list = new List<CommunityCursorPack>();
        foreach (string dir in Directory.GetDirectories(root))
        {
            string ini = Path.Combine(dir, "pack.ini");
            if (!File.Exists(ini)) continue;
            string id = Path.GetFileName(dir);
            // Curated GitHub catalog: Bibata family plus verified MIT packs.
            if (!id.StartsWith("bibata-", StringComparison.OrdinalIgnoreCase) &&
                !CuratedExtraPackIds.Contains(id)) continue;
            var values = ReadIni(ini);
            list.Add(new CommunityCursorPack(
                id,
                Get(values, "name") ?? id,
                Get(values, "category") ?? "Community",
                Get(values, "author") ?? "Unknown",
                Get(values, "license") ?? "Unknown",
                Get(values, "url") ?? string.Empty,
                dir));
        }

        return list.OrderBy(x => x.Category).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static CommunityCursorPack StagePersistentPack(CommunityCursorPack pack)
    {
        string target = Path.Combine(PersistentRoot, pack.Id);
        Directory.CreateDirectory(target);

        foreach (string source in Directory.GetFiles(pack.Folder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(pack.Folder, source);
            string destination = Path.Combine(target, relative);
            string? parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);
            File.Copy(source, destination, true);
        }

        return pack with { Folder = target };
    }

    public static CommunityCursorPack? DetectAppliedPack()
    {
        foreach (CommunityCursorPack pack in LoadBundledPacks())
        {
            if (IsApplied(pack))
                return pack;
        }
        return null;
    }

    public static void SyncDetectedActivePackMetadata()
    {
        CommunityCursorPack? detected = DetectAppliedPack();
        if (detected == null)
            return;

        using var app = Registry.CurrentUser.CreateSubKey(AppKeyPath, true);
        app?.SetValue("CommunityPack", detected.Id, RegistryValueKind.String);
        app?.SetValue("CommunityPackName", detected.Name, RegistryValueKind.String);
        app?.SetValue("Skin", "WindowsDefault", RegistryValueKind.String);
    }

    private static List<(string Role, string Path)> ResolveValidatedRoles(string folder)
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


    private readonly record struct CursorMutation(
        bool Metadata, string Name, object Value, RegistryValueKind Kind);

    private readonly record struct CursorSavedValue(
        bool Exists, object? Value, RegistryValueKind Kind);


    public static string CurrentCommunityPackId
    {
        get
        {
            using var app = Registry.CurrentUser.OpenSubKey(AppKeyPath);
            return app?.GetValue("CommunityPack") as string ?? string.Empty;
        }
    }

    public static string CurrentCommunityPackName
    {
        get
        {
            using var app = Registry.CurrentUser.OpenSubKey(AppKeyPath);
            return app?.GetValue("CommunityPackName") as string ?? string.Empty;
        }
    }


}
