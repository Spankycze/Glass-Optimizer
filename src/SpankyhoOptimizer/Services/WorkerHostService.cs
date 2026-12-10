using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerHostService
{
    private const string WorkerSwitch = "--worker";

    public static bool IsWorkerRequest(string[] args) =>
        Array.FindIndex(args, x => x.Equals(WorkerSwitch, StringComparison.OrdinalIgnoreCase)) >= 0;

    public static async Task<bool> TryHandleAsync(string[] args)
    {
        int index = Array.FindIndex(args, x => x.Equals(WorkerSwitch, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= args.Length) return false;
        WorkerExecutionContext.IsWorker = true;
        string action = args[index + 1];
        if (WorkerPrivilegePolicy.RequiresElevation(action) && !WorkerPrivilegePolicy.IsAdministrator())
            throw new UnauthorizedAccessException("Privileged worker action requires an elevated worker process.");

        string output = WorkerIpcSecurity.ValidateOutputPath(
            GetArg(args, "--worker-out") ?? throw new InvalidOperationException("Missing --worker-out."));
        string? arg = GetArg(args, "--worker-arg");
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(40));
        object result;
        try
        {
            result = action.Equals("ai-option", StringComparison.OrdinalIgnoreCase)
                ? await WorkerMutationService.RunAiOptionAsync(WorkerPayloads.Decode<AiWorkerRequest>(arg), cts.Token,
                    line => Console.Out.WriteLine(line), line => Console.Error.WriteLine(line)).ConfigureAwait(false)
                : await ExecuteAsync(action, arg, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // An elevated worker cannot redirect its streams, so this file is the
            // only channel that carries a reason back. Without it every privileged
            // failure reaches the user as an empty "selhal: ".
            TryWriteFailure(output, ex);
            throw;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // Never truncate an existing file or follow a pre-created leaf symlink.
        // Re-check the output scope after long-running privileged work.
        await using (var stream = new FileStream(WorkerIpcSecurity.ValidateOutputPath(output),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            await JsonSerializer.SerializeAsync(stream, result, result.GetType(), cancellationToken: cts.Token).ConfigureAwait(false);
        return true;
    }

    private static void TryWriteFailure(string output, Exception ex)
    {
        try
        {
            string path = WorkerIpcSecurity.ValidateOutputPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string payload = JsonSerializer.Serialize(new WorkerFailure(
                ex.InnerException is { } inner && !string.IsNullOrWhiteSpace(inner.Message)
                    ? ex.Message + " " + inner.Message
                    : ex.Message));
            try
            {
                File.WriteAllText(path, payload);
            }
            catch (IOException)
            {
                // A cancelled long action can leave a half-written answer behind;
                // the failure note is the only thing the caller can still use.
                File.Delete(path);
                File.WriteAllText(path, payload);
            }
        }
        catch { }
    }

    private static string? GetArg(string[] args, string name)
    {
        int i = Array.FindIndex(args, x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    internal static readonly HashSet<string> HandledActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "service-set", "service-set-batch", "debloat-remove", "debloat-restore",
        "repair-scan", "repair-network", "repair-bad-tweaks", "default-guard-repair", "green-ethernet-disable", "interface-mtu-set",
        "feature-set",
        "tweak-set", "tweak-restore", "process-run", "windows-update-pause",
        "task-set", "task-set-batch", "usb-power-disable", "intel-bluetooth-device-state", "disconnected-usb-hid-remove", "startup-set", "startup-delete",
        "modernizer-adaptive", "modernizer-startup-apply", "modernizer-startup-restore",
        "modernizer-maintenance-apply", "modernizer-maintenance-restore",
        "modernizer-vendor-apply", "modernizer-vendor-restore",
        "modernizer-network-optimize", "modernizer-network-restore", "modernizer-retrim",
        "sfc", "dism-repair", "ai-option",
        "stream-smoke", "delay-smoke", "selfdiag"
    };

    // Whether the host dispatches an action bounds what a privileged caller may
    // ask for, so the core answers the name it carries; the managed set above
    // stays in charge for a name it declines to read.
    internal static bool IsHandledAction(string action) =>
        RustNativeCore.TryReadWorkerActionIsHandled(action, out bool handled)
            ? handled
            : HandledActions.Contains(action);

    private static async Task<object> ExecuteAsync(string action, string? arg, CancellationToken token)
    {
        return await ExecuteAsyncPhase(action, arg, token);
    }

    private static async Task<WorkerAck> RunStreamSmokeAsync(CancellationToken token)
    {
        await Console.Out.WriteLineAsync("STREAM_OUT_1", token).ConfigureAwait(false);
        await Task.Delay(80, token).ConfigureAwait(false);
        await Console.Error.WriteLineAsync("STREAM_ERR_1", token).ConfigureAwait(false);
        await Task.Delay(80, token).ConfigureAwait(false);
        await Console.Out.WriteLineAsync("STREAM_OUT_2", token).ConfigureAwait(false);
        return new WorkerAck();
    }

    private static async Task<WorkerAck> RunDelaySmokeAsync(CancellationToken token)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        return new WorkerAck();
    }}
