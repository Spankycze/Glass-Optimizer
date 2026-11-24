using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int TweakDependencyRulesAbi = 0x000D5000;
    private static int _tweakDependencyRulesAbi = -1;

    private static bool TweakDependencyRulesAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_tweakDependencyRulesAbi < 0)
                _tweakDependencyRulesAbi = Version >= TweakDependencyRulesAbi ? 1 : 0;
            return _tweakDependencyRulesAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_dependency_issue_mask(ushort state);

    internal static bool TryTweakDependencyIssueMask(ushort state, out int mask)
    {
        mask = 0;
        if (!TweakDependencyRulesAvailable)
            return false;
        try
        {
            int verdict = spanky_tweak_dependency_issue_mask(state);
            if (verdict is < 0 or > 15)
                return false;
            mask = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _tweakDependencyRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
