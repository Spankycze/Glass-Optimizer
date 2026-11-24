using System;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static class AiAutomaticMutationGuard
{
    public static bool IsProtectedManualSection(TweakDefinition tweak)
    {
        // The section table and the Explorer group test are what keep the
        // automatic tuner out of manual-only territory, so the core answers
        // them; the chain below is the rule for a core that gives no verdict.
        if (RustNativeCore.TryReadAiTweakSectionIsManual(tweak.Section, tweak.Group, out bool manual))
            return manual;

        return tweak.Section.Equals("system", StringComparison.OrdinalIgnoreCase) ||
               tweak.Section.Equals("ui", StringComparison.OrdinalIgnoreCase) ||
               tweak.Section.Equals("privacy", StringComparison.OrdinalIgnoreCase) ||
               tweak.Section.Equals("defender", StringComparison.OrdinalIgnoreCase) ||
               tweak.Group.Contains("Explorer", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsAiOwnedMutation(TweakDefinition tweak)
    {
        if (RustNativeCore.TryReadAiTweakIdIsOwned(tweak.Id, out bool owned))
            return owned;

        return tweak.Id.StartsWith("ai.", StringComparison.OrdinalIgnoreCase);
    }

    public static bool Blocks(TweakDefinition tweak) =>
        IsAiOwnedMutation(tweak) && IsProtectedManualSection(tweak);

    public static string Reason(TweakDefinition tweak) =>
        Blocks(tweak)
            ? "AI automatic mutation blocked: System/UI/Explorer/Security are manual-only."
            : string.Empty;
}
