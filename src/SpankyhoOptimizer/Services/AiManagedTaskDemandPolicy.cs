namespace SpankyhoOptimizer.Services;

/// <summary>
/// A disabled but actively executing Task Scheduler task is live OS/application
/// demand. An AI-owned disable must not suppress its next scheduled execution.
/// This is a one-way restore gate, never admission for a new task disable.
/// NativeCore-only: without the native core no AI restore demand is reported.
/// </summary>
internal static class AiManagedTaskDemandPolicy
{
    internal static bool RequiresImmediateRestore(
        AiSystemRuntimeItemState state, TaskRuntimeState task) =>
        RustNativeCore.TryAiManagedTaskRequiresRestore(
            state.Kind, state.Managed, state.Sleeping, state.OriginalTaskEnabled == true,
            task.Enabled, task.Running, out bool restore) && restore;
}