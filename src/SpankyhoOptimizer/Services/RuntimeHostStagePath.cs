using System.IO;

namespace SpankyhoOptimizer.Services;

public static class RuntimeHostStagePath
{
    // The staged version a running build can actually resolve. Pruning and
    // launching must agree on this one value, or cleanup could delete a live host.
    internal static string CurrentVersion =>
        typeof(RuntimeHostStagePath).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    internal static string GetRoot(string localAppData) =>
        Path.Combine(localAppData, "SpankyhoOptimizer", "RuntimeHost");

    public static string GetDirectory(string localAppData, string version) =>
        Path.Combine(GetRoot(localAppData), version);

    public static string GetHostPath(string localAppData, string version) =>
        Path.Combine(GetDirectory(localAppData, version), "SpankyhoOptimizer.RuntimeHost.exe");
}
