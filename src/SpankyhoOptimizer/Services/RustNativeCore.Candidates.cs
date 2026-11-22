using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PageCacheEntry
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Section;
        public long Updated;
        public int SectionLength;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ui_page_cache_capacity(int count, int maxPages, int maxEvictions);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ui_page_cache_evictions([In] PageCacheEntry[] entries, int count,
        [MarshalAs(UnmanagedType.LPWStr)] string? current, int currentLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? target, int targetLength,
        int maxPages, int maxEvictions, [Out] int[] output, uint capacity);

    // Bounded page-cache eviction is a memory heuristic, not an ownership or
    // safety decision, so unavailability is reported as null and the caller
    // keeps its own managed selection instead of failing navigation.
    internal static string[]? TryPageCacheEvictions(System.Collections.Generic.IReadOnlyList<UiPageCacheBudgetEntry> present,
        string? current, string? target, int maxPages, int maxEvictions)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return null;
        try
        {
            int desired = spanky_ui_page_cache_capacity(present.Count, maxPages, maxEvictions);
            if (desired <= 0) return desired == 0 ? Array.Empty<string>() : null;
            var entries = new PageCacheEntry[present.Count];
            for (int i = 0; i < entries.Length; i++)
            {
                UiPageCacheBudgetEntry entry = present[i];
                entries[i] = new() { Section = entry.Section, Updated = entry.LastUsedUtc.Ticks,
                    SectionLength = entry.Section?.Length ?? -1 };
            }
            int[] indexes = new int[desired];
            int count = spanky_ui_page_cache_evictions(entries, entries.Length,
                current, current?.Length ?? -1, target, target?.Length ?? -1,
                maxPages, maxEvictions, indexes, (uint)indexes.Length);
            if (count < 0 || count > indexes.Length) return null;
            var result = new string[count];
            for (int i = 0; i < count; i++)
            {
                if (indexes[i] < 0 || indexes[i] >= present.Count) return null;
                result[i] = present[indexes[i]].Section;
            }
            return result;
        }
        catch (EntryPointNotFoundException) { _available = false; return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private const int CandidateMaxName = 32_768;
    private const int CandidateMaxText = 1_048_576;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_candidate_query(uint operation,
        [MarshalAs(UnmanagedType.LPWStr)] string? first, uint firstLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? second, uint secondLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? third, uint thirdLength);

    // Lengths, rather than terminators/UTF-8 conversion, preserve every UTF-16
    // unit, including embedded NULs and unpaired surrogates.
    internal static bool TryAiCandidateQuery(uint operation, string? first,
        string? second, string? third, out int result)
    {
        result = -1;
        int firstLimit = operation is 0 or 1 ? 256 : operation == 2 ? CandidateMaxText : CandidateMaxName;
        if (operation > 3 || first is null || first.Length > firstLimit ||
            (operation is 1 or 2 && second is null) ||
            (second?.Length ?? 0) > (operation == 1 ? CandidateMaxText : CandidateMaxName) ||
            (third?.Length ?? 0) > CandidateMaxName || !IsAvailable || Version < RuntimePolicyAbi)
            return false;
        try
        {
            result = spanky_ai_candidate_query(operation, first, (uint)first.Length,
                second, (uint)(second?.Length ?? 0), third, (uint)(third?.Length ?? 0));
            return operation == 1 ? result is >= 0 and <= 7 : result is 0 or 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The automatic priority feature is removed; this entry stays only so the
    // retirement cleanup can re-verify an ownership record an older version
    // wrote before it restores that process.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_priority_trusted_path(
        [MarshalAs(UnmanagedType.LPWStr)] string? name, uint nameLength,
        [MarshalAs(UnmanagedType.LPWStr)] string path, uint pathLength,
        [MarshalAs(UnmanagedType.LPWStr)] string windows, uint windowsLength,
        [MarshalAs(UnmanagedType.LPWStr)] string programFiles, uint programFilesLength,
        [MarshalAs(UnmanagedType.LPWStr)] string programFilesX86, uint programFilesX86Length,
        [MarshalAs(UnmanagedType.LPWStr)] string local, uint localLength);

    internal static bool AutomaticPriorityTrustedPath(string? name, string path,
        string windows, string programFiles, string programFilesX86, string local)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            return spanky_ai_priority_trusted_path(name, (uint)(name?.Length ?? 0), path, (uint)path.Length,
                windows, (uint)windows.Length, programFiles, (uint)programFiles.Length,
                programFilesX86, (uint)programFilesX86.Length, local, (uint)local.Length) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal sealed class CandidateAccumulatorHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CandidateAccumulatorHandle() : base(true) { }

        protected override bool ReleaseHandle()
        {
            // Do not gate destruction on IsAvailable: an owned Box must still
            // be released if another call has subsequently disabled admission.
            try { spanky_ai_accumulator_destroy(handle); return true; }
            catch (EntryPointNotFoundException) { return false; }
            catch (DllNotFoundException) { return false; }
            catch (BadImageFormatException) { return false; }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CandidateSelection
    {
        public double Cpu;
        public int FirstId;
        public int SecondId;
        public uint FirstLength;
        public uint SecondLength;
        public uint Count;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern CandidateAccumulatorHandle spanky_ai_accumulator_create();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_ai_accumulator_destroy(IntPtr handle);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_accumulator_reset(CandidateAccumulatorHandle handle);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_accumulator_add(CandidateAccumulatorHandle handle, int pid,
        [MarshalAs(UnmanagedType.LPWStr)] string name, uint nameLength, double cpu, byte observed);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_accumulator_total(CandidateAccumulatorHandle handle, out double total);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_accumulator_selection(CandidateAccumulatorHandle handle,
        out CandidateSelection selection);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_accumulator_text(CandidateAccumulatorHandle handle, uint kind,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 3)] char[]? output,
        uint capacity, out uint length);

    internal static CandidateAccumulatorHandle? CreateAiCandidateAccumulator()
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return null;
        try
        {
            var handle = spanky_ai_accumulator_create();
            if (!handle.IsInvalid) return handle;
            handle.Dispose();
        }
        catch (EntryPointNotFoundException) { _available = false; }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
        return null;
    }

    private static bool CandidateHandleAvailable(CandidateAccumulatorHandle? handle) =>
        handle is { IsInvalid: false, IsClosed: false } && IsAvailable && Version >= RuntimePolicyAbi;

    internal static bool TryResetAiCandidateAccumulator(CandidateAccumulatorHandle? handle)
    {
        if (!CandidateHandleAvailable(handle)) return false;
        try { return spanky_ai_accumulator_reset(handle!) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAddAiCandidateProcess(CandidateAccumulatorHandle? handle,
        int pid, string name, double cpu, bool observed)
    {
        if (!CandidateHandleAvailable(handle) || name is null || name.Length > CandidateMaxName) return false;
        try { return spanky_ai_accumulator_add(handle!, pid, name, (uint)name.Length, cpu, (byte)(observed ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetAiCandidateTotal(CandidateAccumulatorHandle? handle, out double total)
    {
        total = double.NaN;
        if (!CandidateHandleAvailable(handle)) return false;
        try
        {
            if (spanky_ai_accumulator_total(handle!, out double value) != 1) return false;
            total = value;
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Caller holds the per-instance lock across size/query/copy. Never expose
    // a pointer into Rust-owned storage, and never interpret an error as empty evidence.
    private static bool TryReadAiCandidateText(CandidateAccumulatorHandle handle, uint kind, out char[] text)
    {
        text = Array.Empty<char>();
        if (spanky_ai_accumulator_text(handle, kind, null, 0, out uint length) != 1 || length > CandidateMaxText)
            return false;
        if (length == 0) return true;
        var buffer = new char[(int)length];
        if (spanky_ai_accumulator_text(handle, kind, buffer, length, out uint written) != 1 || written != length)
            return false;
        text = buffer;
        return true;
    }

    internal static bool TryGetAiCandidateComponents(CandidateAccumulatorHandle? handle, out string components)
    {
        components = string.Empty;
        if (!CandidateHandleAvailable(handle)) return false;
        try
        {
            if (!TryReadAiCandidateText(handle!, 0, out var text)) return false;
            components = new string(text);
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySelectAiCandidateForeground(CandidateAccumulatorHandle? handle,
        out ForegroundCpuSelectionResult result)
    {
        result = new(string.Empty, double.NaN);
        if (!CandidateHandleAvailable(handle)) return false;
        try
        {
            if (spanky_ai_accumulator_selection(handle!, out var selected) != 1 || selected.Count > 2 ||
                selected.FirstLength > CandidateMaxName || selected.SecondLength > CandidateMaxName ||
                !TryReadAiCandidateText(handle!, 1, out var text) ||
                text.Length != selected.FirstLength + selected.SecondLength)
                return false;
            // Rust has already selected stable top-two and ordered them by PID.
            // Keep the original C# integer/current-culture string formatting.
            string key = selected.Count == 0 ? string.Empty :
                selected.FirstId + ":" + new string(text, 0, (int)selected.FirstLength);
            if (selected.Count == 2)
                key += "|" + selected.SecondId + ":" + new string(text, (int)selected.FirstLength, (int)selected.SecondLength);
            result = new(key, selected.Cpu);
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
