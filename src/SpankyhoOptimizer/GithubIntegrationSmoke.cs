using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

// Explicit regression command only. Fixtures never change a real service or run upstream scripts.
internal static partial class GithubIntegrationSmoke
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static object? Call(string type, string method, params object?[] args)
    {
        var t = typeof(UpstreamSourceUpdateService).Assembly.GetType("SpankyhoOptimizer.Services." + type) ?? typeof(App).Assembly.GetType("SpankyhoOptimizer.Services." + type)
            ?? throw new InvalidOperationException("Missing production integration: " + type);
        var m = t.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing integration operation: " + method);
        try { return m.Invoke(null, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        { ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    private static void Require(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); }
    private static async Task<object> Batch(bool skip, Func<ServiceChangeRequest, CancellationToken, Task> apply, CancellationToken token = default)
    {
        var items = new[] { new ServiceChangeRequest("missing", 3), new ServiceChangeRequest("present", 3) };
        var task = (Task)Call("ServiceBatchExecution", "RunAsync", items, apply, skip, token)!;
        await task.ConfigureAwait(false);
        return task.GetType().GetProperty("Result")!.GetValue(task)!;
    }
    private static string[] Field(object value, string name) => (string[])value.GetType().GetProperty(name)!.GetValue(value)!;

    internal static async Task RunAsync()
    {
        var state = new GithubSmokeState();
        await GithubSmokePhaseAAsync(state);
        await GithubSmokePhaseBAsync(state);
        await GithubSmokeImportPhaseAsync(state);
        await GithubSmokeCachePhaseAsync(state);
        await GithubSmokeWorkerPhaseAsync(state);
        string report = Path.Combine(LogService.Root, "github-integration-smoke.json");
        await File.WriteAllTextAsync(report, JsonSerializer.Serialize(new { version=typeof(App).Assembly.GetName().Version?.ToString(), utc=DateTime.UtcNow, passed=state.Failures==0, results=state.Results }, JsonOptions)).ConfigureAwait(false);
        if (state.Failures != 0) throw new InvalidOperationException("GitHub integration regression failures: " + state.Failures);
    }
}
