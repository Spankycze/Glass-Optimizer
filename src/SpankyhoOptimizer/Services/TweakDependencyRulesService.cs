using System;
using System.Collections.Generic;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static class TweakDependencyRulesService
{
    public static IEnumerable<TweakPreflightIssue> Evaluate(IReadOnlyDictionary<string, TweakDefinition> dirty)
    {
        if (RustNativeCore.TryTweakDependencyIssueMask(CaptureState(dirty), out int mask))
        {
            foreach (TweakPreflightIssue issue in NativeIssues(mask))
                yield return issue;
            yield break;
        }

        foreach (TweakPreflightIssue issue in ManagedEvaluate(dirty))
            yield return issue;
    }

    private static ushort CaptureState(IReadOnlyDictionary<string, TweakDefinition> dirty)
    {
        ushort state = 0;
        Add("net.rssglobal", 1 << 0, 1 << 5);
        Add("net.rss", 1 << 1, 1 << 6);
        Add("sys.vbs", 1 << 2, 1 << 7);
        Add("sys.hvci", 1 << 3, 1 << 8);
        Add("sys.hypervisor", 1 << 4, 1 << 9);
        return state;

        void Add(string id, int presentBit, int pendingBit)
        {
            if (!dirty.TryGetValue(id, out TweakDefinition? tweak))
                return;
            state |= (ushort)presentBit;
            if (tweak.Pending)
                state |= (ushort)pendingBit;
        }
    }

    private static IEnumerable<TweakPreflightIssue> NativeIssues(int mask)
    {
        if ((mask & 1) != 0)
            yield return new("net.rssglobal", "Receive Side Scaling", "Block",
                "Globální RSS a registry RSS musí mít stejný cílový stav.");
        if ((mask & 2) != 0)
            yield return new("sys.vbs", "VBS / HVCI", "Block",
                "VBS nelze bezpečně označit jako vypnuté, zatímco HVCI zůstává aktivní.");
        if ((mask & 4) != 0)
            yield return new("sys.vbs", "VBS", "Warn",
                "HVCI není součástí stejné dávky; výsledný virtualizační stav bude po aplikaci znovu ověřen.");
        if ((mask & 8) != 0)
            yield return new("sys.hypervisor", "Virtualization stack", "Warn",
                "Hypervisor a VBS mají rozdílný cílový stav; po restartu zkontroluj virtualizační funkce.");
    }

    internal static IEnumerable<TweakPreflightIssue> ManagedEvaluate(
        IReadOnlyDictionary<string, TweakDefinition> dirty)
    {
        if (dirty.TryGetValue("net.rssglobal", out var rssGlobal) &&
            dirty.TryGetValue("net.rss", out var rssRegistry) &&
            rssGlobal.Pending != rssRegistry.Pending)
            yield return new("net.rssglobal", "Receive Side Scaling", "Block",
                "Globální RSS a registry RSS musí mít stejný cílový stav.");

        if (dirty.TryGetValue("sys.vbs", out var vbs) &&
            dirty.TryGetValue("sys.hvci", out var hvci) &&
            vbs.Pending && !hvci.Pending)
            yield return new("sys.vbs", "VBS / HVCI", "Block",
                "VBS nelze bezpečně označit jako vypnuté, zatímco HVCI zůstává aktivní.");

        if (dirty.TryGetValue("sys.vbs", out vbs) && vbs.Pending && !dirty.ContainsKey("sys.hvci"))
            yield return new("sys.vbs", "VBS", "Warn",
                "HVCI není součástí stejné dávky; výsledný virtualizační stav bude po aplikaci znovu ověřen.");
        if (dirty.TryGetValue("sys.hypervisor", out var hyper) &&
            dirty.TryGetValue("sys.vbs", out vbs) &&
            hyper.Pending != vbs.Pending)
            yield return new("sys.hypervisor", "Virtualization stack", "Warn",
                "Hypervisor a VBS mají rozdílný cílový stav; po restartu zkontroluj virtualizační funkce.");
    }
}
