namespace SpankyhoOptimizer.Services;

internal readonly record struct ForegroundCpuSelectionResult(string WorkloadKey, double CpuPercent);
