using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerMutationService
{
    // The undo half of RemovePackageAsync. A removal scoped to the current user
    // leaves the package staged machine-wide, so re-registering that staged copy
    // restores the app without a download. A package that is no longer staged
    // (removed for all users, or deprovisioned) has no local manifest left, and
    // only the Store can bring it back - saying so is the honest verdict.
    public static async Task<WorkerAck> RestorePackageAsync(DebloatRestoreRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string fullName = request.PackageFullName ?? string.Empty;
        int separator = fullName.IndexOf('_');
        if (separator <= 0 || separator == fullName.Length - 1)
            throw new InvalidOperationException("Neplatná identita balíčku; obnovení zablokováno.");
        if (InstalledAppService.IsProtectedPackageName(fullName[..separator]))
            throw new InvalidOperationException("Chráněný systémový balík nelze touto cestou obnovit.");
        // An app the user reinstalled from the Store in the meantime is already
        // in the state the restore would produce; repeating the deployment only
        // risks replacing a newer version.
        if (InstalledAppService.IsPackageRegistered(fullName, allUsers: false))
            return new WorkerAck();
        var staged = InstalledAppService.FindRegisteredPackage(fullName, allUsers: true, includeDetails: true);
        if (staged is not { } package || package.IsFramework || package.IsResourcePackage ||
            InstalledAppService.IsProtectedPackageName(package.Name))
            throw new InvalidOperationException(
                "Balík už Windows nedrží lokálně; obnovit ho může jen Microsoft Store.");
        string? root = package.InstalledRoot;
        string manifest = string.IsNullOrWhiteSpace(root) ? string.Empty : Path.Combine(root, "AppxManifest.xml");
        if (manifest.Length == 0 || !File.Exists(manifest))
            throw new InvalidOperationException(
                "Manifest balíčku už na disku není; obnovit ho může jen Microsoft Store.");
        var pm = new PackageManager();
        // The projection has no single-argument registration: it asks for the
        // manifest, the dependency URIs and the deployment flags. Every
        // dependency of a package Windows still stages is already registered,
        // so an empty list is the accurate answer, not a shortcut.
        var deployment = await pm.AddPackageAsync(new Uri(manifest), Array.Empty<Uri>(), DeploymentOptions.None)
            .AsTask(token).ConfigureAwait(false);
        if (deployment.ExtendedErrorCode != null)
            throw new InvalidOperationException(deployment.ErrorText ?? deployment.ExtendedErrorCode.Message);
        if (!InstalledAppService.IsPackageRegistered(fullName, allUsers: false))
            throw new InvalidOperationException("Read-back balík stále nevidí jako obnovený.");
        return new WorkerAck();
    }

    public static async Task<WorkerAck> SetFeatureAsync(FeatureRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Worker payloads are untrusted and the name is interpolated straight
        // into the dism argument line: a space or quote would append or steer
        // DISM switches instead of selecting a feature. Only a bare identifier
        // may pass, the same recheck discipline SetTaskAsync applies to COM.
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 128 ||
            !request.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            throw new InvalidOperationException(
                "Windows Feature name is not a bare identifier; operation blocked.");
        string args = request.Disable
            ? $"/Online /Disable-Feature /FeatureName:{request.Name} /NoRestart /English"
            : $"/Online /Enable-Feature /FeatureName:{request.Name} /All /NoRestart /English";
        var r = await ProcessRunner.RunAsync("dism.exe", args, TimeSpan.FromMinutes(5), token).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut);

        WindowsFeatureStateService.Invalidate();
        var verify = await ProcessRunner.RunAsync(
            "dism.exe",
            $"/Online /Get-FeatureInfo /FeatureName:{request.Name} /English",
            TimeSpan.FromSeconds(30),
            token).ConfigureAwait(false);
        if (!verify.Success)
            throw new InvalidOperationException("Windows Feature read-back selhal: " + verify.StdErr + verify.StdOut);

        string output = verify.StdOut ?? string.Empty;
        bool confirmed = request.Disable
            ? output.IndexOf("State : Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
              output.IndexOf("State : Disable Pending", StringComparison.OrdinalIgnoreCase) >= 0
            : output.IndexOf("State : Enabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
              output.IndexOf("State : Enable Pending", StringComparison.OrdinalIgnoreCase) >= 0;

        if (!confirmed)
            throw new InvalidOperationException(
                $"Windows Feature read-back nepotvrdil požadovaný stav {request.Name}. DISM výstup: {output.Trim()}");

        WindowsFeatureStateService.Invalidate();
        return new WorkerAck();
    }

    public static async Task<WorkerAck> RunSfcAsync(CancellationToken token)
    {
        var r = await ProcessRunner.RunAsync("sfc.exe", "/scannow", TimeSpan.FromMinutes(30), token);
        if (!r.Success)
            throw new InvalidOperationException(
                $"SFC nepotvrdil úspěšné dokončení (exit {r.ExitCode}); výsledek kontroly nebo opravy je neúplný. " +
                r.StdErr + r.StdOut);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> RunDismRepairAsync(CancellationToken token)
    {
        var r = await ProcessRunner.RunAsync("dism.exe", "/Online /Cleanup-Image /RestoreHealth /NoRestart /English", TimeSpan.FromMinutes(45), token);
        if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut);
        return new WorkerAck();
    }

    public static async Task<AiWorkerResult> RunAiOptionAsync(AiWorkerRequest request, CancellationToken token,
        Action<string>? onStdOut = null, Action<string>? onStdErr = null)
    {
        var r = await ZoicwareToolsService.RunAiOperationStreamingAsync(request, token, onStdOut, onStdErr);
        return new AiWorkerResult(r.ExitCode, r.StdOut, r.StdErr);
    }

    public static async Task<WorkerAck> SetWindowsUpdatePauseAsync(BooleanMutationRequest request, CancellationToken token)
    {
        await AdvancedCenterService.SetWindowsUpdatePauseAsync(request.Enabled, token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<string[]> ApplyModernizerAdaptiveAsync(ModernizerAdaptiveRequest request, CancellationToken token)
    {
        var result = await WindowsModernizerService.ApplyAdaptiveRecommendedAsync(request.Report, token).ConfigureAwait(false);
        return result.ToArray();
    }

    public static async Task<WorkerAck> ApplyModernizerStartupAsync(CancellationToken token)
    {
        await WindowsModernizerService.ApplyStartupProfileAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> RestoreModernizerStartupAsync(CancellationToken token)
    {
        await WindowsModernizerService.RestoreStartupProfileAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> ApplyModernizerMaintenanceAsync(CancellationToken token)
    {
        await WindowsModernizerService.ApplySystemMaintenanceAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> RestoreModernizerMaintenanceAsync(CancellationToken token)
    {
        await WindowsModernizerService.RestoreSystemMaintenanceAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> ApplyModernizerVendorAsync(CancellationToken token)
    {
        await WindowsModernizerService.ApplyVendorIdleAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> RestoreModernizerVendorAsync(CancellationToken token)
    {
        await WindowsModernizerService.RestoreVendorIdleAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static Task<int> OptimizeModernizerNetworkAsync(CancellationToken token) =>
        WindowsModernizerService.OptimizeNetworkAsync(token);

    public static async Task<WorkerAck> RestoreModernizerNetworkAsync(CancellationToken token)
    {
        await WindowsModernizerService.RestoreNetworkAsync(token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static Task<string> RetrimModernizerAsync(CancellationToken token) =>
        WindowsModernizerService.RetrimFixedDrivesAsync(token);

    public static async Task<WorkerAck> SetStartupAsync(StartupStateChangeRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await StartupManagerService.SetEnabledAsync(request.Item, request.Enabled, token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static async Task<WorkerAck> DeleteStartupAsync(StartupDeleteRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await StartupManagerService.DeleteAsync(request.Item, token).ConfigureAwait(false);
        return new WorkerAck();
    }

    public static Task<WorkerAck> SetTaskAsync(TaskStateChangeRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Worker payloads are untrusted. Recheck before any privileged COM.
        TaskSchedulerService.EnsureTaskMutationAllowed(request.Path, request.Enabled);
        TaskSchedulerComService.SetEnabled(request.Path, request.Enabled, token);
        TaskRuntimeState actual = TaskSchedulerComService.GetRuntimeState(request.Path, token);
        if (actual.Enabled != request.Enabled)
            throw new InvalidOperationException($"Task worker read-back nepotvrdil stav {request.Path}. Požadováno={request.Enabled}, skutečnost={actual.Enabled}.");
        return Task.FromResult(new WorkerAck());
    }

    public static Task<string[]> SetTasksBatchAsync(TaskStateBatchRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var changes = TaskSchedulerService.PrepareTaskMutationBatch(
            request.Items.Select(x => (x.Path, x.Enabled)).ToArray());
        // A forged batch must not partially modify tasks, including
        // conflicting duplicate states of the same physical task.
        if (changes.Length == 0) return Task.FromResult(Array.Empty<string>());
        string[] errors = TaskSchedulerComService.SetEnabledBatch(changes, token);
        if (errors.Length != 0) return Task.FromResult(errors);

        var paths = changes.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var states = TaskSchedulerComService.GetRuntimeStates(paths, token);
        var verifyErrors = changes
            .Where(x => !states.TryGetValue(x.Path, out var state) || state.Enabled != x.Enabled)
            .Select(x => $"{x.Path}: worker read-back nepotvrdil stav {x.Enabled}.")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return Task.FromResult(verifyErrors);
    }

    public static async Task<ProcessResult> RunPrivilegedProcessAsync(PrivilegedProcessRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        PrivilegedProcessRunner.ValidateRequest(request.File, request.Arguments);
        TimeSpan timeout = TimeSpan.FromSeconds(Math.Clamp(request.TimeoutSeconds, 1, 3600));
        return await ProcessRunner.RunAsync(request.File, request.Arguments, timeout, token).ConfigureAwait(false);
    }

    public static async Task<TweakWorkerResult> SetTweakAsync(TweakWorkerRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tweak = ResolveTweak(request.Id);
        var module = OptimizerModuleRuntime.From(tweak);
        await module.ApplyAsync(request.Enabled, token).ConfigureAwait(false);

        bool actual = await module.VerifyAsync(token).ConfigureAwait(false);
        if (actual != request.Enabled)
            throw new InvalidOperationException($"{tweak.Name}: elevated worker read-back nepotvrdil požadovaný stav {request.Enabled}.");

        return new TweakWorkerResult(actual, "Verified");
    }

    public static async Task<TweakWorkerResult> RestoreTweakAsync(TweakWorkerRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tweak = ResolveTweak(request.Id);
        var module = OptimizerModuleRuntime.From(tweak);
        if (!module.CanRestoreOriginal)
            throw new InvalidOperationException($"{tweak.Name}: explicitní obnova původní hodnoty není dostupná.");

        await module.RestoreOriginalAsync(token).ConfigureAwait(false);
        bool actual = await module.VerifyAsync(token).ConfigureAwait(false);
        return new TweakWorkerResult(actual, "Restored");
    }

    private static SpankyhoOptimizer.Models.TweakDefinition ResolveTweak(string id)
    {
        foreach (var source in CatalogService.EnumerateTweakSources())
        {
            SpankyhoOptimizer.Models.TweakDefinition? match = null;
            try
            {
                match = source.Factory().FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                LogService.Error("worker-tweak", $"Catalog source failed while resolving {id}: {source.Section}/{source.Sub}", ex);
            }

            if (match != null)
                return match;
        }

        throw new InvalidOperationException("Worker tweak ID nebylo nalezeno v katalogu: " + id);
    }
}
