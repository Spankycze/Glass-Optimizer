using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class LauncherCacheService
{

    private static (List<string> Files, List<string> Directories) EnumerateTreeNoReparsePhase(

        string root, CancellationToken token)
    {
        var files = new List<string>();

        var directories = new List<string>();

        var pending = new Stack<string>();

        pending.Push(root);

        while (pending.Count > 0)

        {

            token.ThrowIfCancellationRequested();

            string directory = pending.Pop();

            if (IsReparsePoint(directory)) continue;

            try

            {

                foreach (string file in Directory.EnumerateFiles(directory))

                {

                    token.ThrowIfCancellationRequested();

                    if (!IsReparsePoint(file)) files.Add(file);

                }

            }

            catch (OperationCanceledException) { throw; }

            catch { }

            try

            {

                foreach (string subdirectory in Directory.EnumerateDirectories(directory))

                {

                    token.ThrowIfCancellationRequested();

                    if (IsReparsePoint(subdirectory)) continue;

                    directories.Add(subdirectory);

                    pending.Push(subdirectory);

                }

            }

            catch (OperationCanceledException) { throw; }

            catch { }

        }

        return (files, directories);
    }
}

