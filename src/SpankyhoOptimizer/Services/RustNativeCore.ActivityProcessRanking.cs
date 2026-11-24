using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int ActivityProcessRankingAbi = 0x000D4A00;
    internal const int ActivityProcessRankingTopCount = 30;

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct ActivityProcessRankCandidate
    {
        internal ActivityProcessRankCandidate(long mb, int id)
        {
            Mb = mb;
            Id = id;
        }

        internal readonly long Mb;
        internal readonly int Id;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_rank_activity_processes(
        [In] ActivityProcessRankCandidate[] candidates,
        nuint candidateLength,
        [Out] int[] rankedIndices,
        nuint rankedCapacity);

    internal static bool IsActivityProcessRankingAvailable =>
        IsAvailable && Version >= ActivityProcessRankingAbi;

    internal static int[]? TryRankActivityProcesses(
        ActivityProcessRankCandidate[] candidates)
    {
        if (!IsActivityProcessRankingAvailable)
            return null;
        try
        {
            var output = new int[Math.Min(ActivityProcessRankingTopCount, candidates.Length)];
            int count = spanky_rank_activity_processes(
                candidates, (nuint)candidates.Length, output, (nuint)output.Length);
            if (count < 0 || count > output.Length)
                return null;
            if (count == 0)
                return Array.Empty<int>();
            if (count != output.Length)
                Array.Resize(ref output, count);
            return output;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _available = false;
            return null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
