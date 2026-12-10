using System;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private enum OptimizationAdvisorKind
    {
        Ok,
        Recommended,
        Test,
        Info
    }

    private Border BuildOptimizationAdvisorRow(
        string title,
        string current,
        string recommended,
        string reason,
        OptimizationAdvisorKind kind,
        Func<Task>? action = null,
        string actionText = "Použít")
    {
        var root = BuildOptimizationAdvisorHeaderPhase(title, kind);
        BuildOptimizationAdvisorValuesPhase(root, current, recommended, kind);
        return BuildOptimizationAdvisorFinishPhase(root, reason, kind, action, actionText);
    }

}
