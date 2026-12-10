using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Runtime.CompilerServices;

namespace SpankyhoOptimizer.Services;

public static partial class LogService
{

    private static void FlushBatchPhase(int limit)
    {
        try
        {
            Directory.CreateDirectory(Root);
            var byPath = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
            var mirror = new StringBuilder();
            int count = 0;
            while (count < limit && Queue.TryDequeue(out var item))
            {
                Interlocked.Decrement(ref _queuedCount);
                if (!byPath.TryGetValue(item.Path, out var sb)) byPath[item.Path] = sb = new StringBuilder();
                sb.Append(item.Line);
                if (item.Mirror && !string.Equals(item.Path, PathName, StringComparison.OrdinalIgnoreCase)) mirror.Append(item.Line);
                count++;
            }
            lock (DiskSync)
            {
                foreach (var pair in byPath)
                {
                    RotateIfNeeded(pair.Key);
                    File.AppendAllText(pair.Key, pair.Value.ToString(), Encoding.UTF8);
                }
                if (mirror.Length > 0)
                {
                    RotateIfNeeded(PathName);
                    File.AppendAllText(PathName, mirror.ToString(), Encoding.UTF8);
                }
            }
        }
        catch { }
    }
}
