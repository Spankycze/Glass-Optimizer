using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static class WorkerMutationService
{
    public static Task<WorkerAck> SetInterfaceMtuAsync(InterfaceMtuChangeRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.InterfaceIndex == 0 || (request.Family != 2 && request.Family != 23) ||
            request.Mtu is < 576 or > 9000 || (request.Family == 23 && request.Mtu < 1280) ||
            string.IsNullOrWhiteSpace(request.AdapterName) || request.AdapterName.Length > 128 ||
            request.AdapterName.Any(char.IsControl))
            throw new InvalidOperationException("Interface MTU request is outside the approved bounds.");
        var adapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
        // Same predicate the MTU section applies, so the worker can never refuse an
        // adapter the UI just offered. The name blocklist is added here, never removed,
        // and `Status == 1` / `Speed > 0` keep their measured meaning from the UI side.
        var target = adapters?.FirstOrDefault(x => MtuOptimizerService.IsEligibleMtuAdapter(
                x.Name, null, x.Type, x.Status == 1, x.Speed) &&
            string.Equals(x.Name, request.AdapterName, StringComparison.OrdinalIgnoreCase) &&
            (request.Family == 2 ? x.Ipv4Index : x.Ipv6Index) == request.InterfaceIndex);
        if (target == null) throw new InvalidOperationException("MTU target is no longer an eligible active adapter.");
        // The worker snapshot has no description column, so the text part of the blocklist
        // only ever saw the name here. The published MTU snapshot does carry it, so the
        // adapter is checked against that row too: it has to be eligible in BOTH snapshots.
        // A missing row or an unavailable snapshot adds no refusal - only a description the
        // shared predicate rejects does, which is the case the UI already rejects.
        var described = RustNativeCore.TryGetMtuAdapterSnapshot()?.FirstOrDefault(x =>
            string.Equals(x.Name, request.AdapterName, StringComparison.OrdinalIgnoreCase) &&
            (request.Family == 2 ? x.Ipv4Index : x.Ipv6Index) == request.InterfaceIndex);
        if (described is not null && !MtuOptimizerService.IsEligibleMtuAdapter(
                described.Value.Name, described.Value.Description,
                described.Value.Type, described.Value.IsUp, described.Value.Speed))
            throw new InvalidOperationException("MTU target is no longer an eligible active adapter.");
        if (!RustNativeCore.TrySetInterfaceMtu(request.InterfaceIndex, request.Family, request.Mtu))
            throw new InvalidOperationException("NativeCore IP interface MTU update failed.");
        return Task.FromResult(new WorkerAck());
    }

    public static Task<WorkerAck> SetIntelBluetoothDeviceStateAsync(
        IntelBluetoothDeviceStateRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        const string prefix = @"USB\VID_8087&PID_";
        string id = request.InstanceId ?? string.Empty;
        if (id.Length is <= 27 or >= 256 || !id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            id.Any(char.IsControl) || id.Contains('"') || id.Length <= prefix.Length + 5 || id[prefix.Length + 4] != '\\' ||
            !id.AsSpan(prefix.Length, 4).ToString().All(Uri.IsHexDigit))
            throw new InvalidOperationException("Intel Bluetooth PnP target is not allowlisted");

        IReadOnlyList<SpankyhoOptimizer.Models.DeviceInfo>? snapshot = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth", CancellationToken.None);
        SpankyhoOptimizer.Models.DeviceInfo? device = snapshot?.FirstOrDefault(item =>
            item.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) &&
            item.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.InstanceId, id, StringComparison.OrdinalIgnoreCase));
        if (device == null || device.ProblemCode is not (0 or 22))
            throw new InvalidOperationException("Intel Bluetooth PnP target missing, ambiguous or unreadable");

        bool alreadyInRequestedState = request.Enable ? device.ProblemCode == 0 : device.ProblemCode == 22;
        if (alreadyInRequestedState) return Task.FromResult(new WorkerAck());
        if (!RustNativeCore.TrySetIntelBluetoothDeviceState(id, request.Enable, out int error))
            throw new InvalidOperationException(
                $"Intel Bluetooth: {DescribeDeviceMutationFailure(error)}");

        IReadOnlyList<SpankyhoOptimizer.Models.DeviceInfo>? readback = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth", CancellationToken.None);
        SpankyhoOptimizer.Models.DeviceInfo? actual = readback?.FirstOrDefault(item =>
            item.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) &&
            item.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.InstanceId, id, StringComparison.OrdinalIgnoreCase));
        int expectedProblem = request.Enable ? 0 : 22;
        if (actual?.ProblemCode != expectedProblem)
        {
            // Compensate only if read-back still identifies this exact target.
            if (actual?.ProblemCode is 0 or 22)
                RustNativeCore.TrySetIntelBluetoothDeviceState(id, enable: !request.Enable, out _);
            throw new InvalidOperationException("Intel Bluetooth PnP read-back failed; compensating restore requested");
        }
        return Task.FromResult(new WorkerAck());
    }

    public static Task<WorkerAck> RemoveDisconnectedUsbHidDeviceAsync(
        DisconnectedUsbHidRemoveRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string id = request.InstanceId ?? string.Empty;
        if (id.Length is < 5 or >= 256 ||
            !(id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) ||
              id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)) ||
            id.Any(char.IsControl) || id.Contains('"'))
            throw new InvalidOperationException("Disconnected USB/HID PnP target is not allowlisted");

        IReadOnlyList<SpankyhoOptimizer.Models.DeviceInfo>? before = RustNativeCore.TryGetPresentDevices();
        if (before == null || before.Any(item => string.Equals(item.InstanceId, id, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("USB/HID removal requires a fresh present-device snapshot proving the target is disconnected");
        IReadOnlyList<string>? disconnected = RustNativeCore.TryGetDisconnectedUsbHidDeviceIds();
        if (disconnected == null || !disconnected.Contains(id, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("USB/HID removal target is not confirmed in the fresh disconnected inventory");
        if (!RustNativeCore.TryRemoveDisconnectedUsbHidDevice(id, out int error))
            throw new InvalidOperationException(
                $"Odebrání odpojeného USB/HID: {DescribeDeviceMutationFailure(error)}");

        IReadOnlyList<string>? readback = RustNativeCore.TryGetDisconnectedUsbHidDeviceIds();
        if (readback == null || readback.Contains(id, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("NativeCore removal read-back still reports the disconnected device");
        return Task.FromResult(new WorkerAck());
    }

    // CONFIGRET is not a Win32 error. Zero also means unavailable/refused in
    // this facade, rather than proof that the requested mutation succeeded.
    private static string DescribeDeviceMutationFailure(int code) => code switch
    {
        0 => "nativní operace není dostupná nebo cíl nebyl potvrzen (kód 0).",
        -1 => "nativní operace odmítla neplatný vstup (kód -1).",
        -2 => "nativní operace nemohla otevřít inventuru zařízení (kód -2).",
        -3 => "inventuru nelze jednoznačně přiřadit k zařízení (kód -3).",
        -4 => "cílové zařízení nebylo nalezeno (kód -4).",
        _ => $"Configuration Manager odmítl operaci (CONFIGRET=0x{unchecked((uint)code):X8})."
    };

    public static Task<WorkerAck> SetServiceAsync(ServiceChangeRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.StartType == 4 && !ServiceSafetyService.CanDisable(request.Name))
            throw new InvalidOperationException(ServiceSafetyService.ExplainBlock(request.Name));
        int? original = ServiceSafetyService.ReadStartType(request.Name);
        if (original is null)
        {
            // Preserve the batch's proven-missing-service (1060) handling
            // without attempting a write merely to obtain an error code.
            if (!RustNativeCore.TryQueryServiceConfig(request.Name, out _, out _, out int readError) && readError != 0)
                throw new System.ComponentModel.Win32Exception(readError,
                    $"{request.Name}: původní stav služby nelze ověřit; změna nebyla provedena.");
            throw new InvalidOperationException($"{request.Name}: původní stav služby nelze ověřit; změna nebyla provedena.");
        }
        if (!NativeCore.ChangeServiceStartType(request.Name, request.StartType, out int error))
            throw new System.ComponentModel.Win32Exception(error, $"{request.Name}: změnu se nepodařilo použít. Win32 chyba {error}.");
        int? actual = ServiceSafetyService.ReadStartType(request.Name);
        if (actual != request.StartType)
        {
            // Do not overwrite an unreadable or concurrently changed state.
            // A compensating write would have no evidence of still owning it.
            ServiceCatalogService.InvalidateCache();
            string recovery = actual == original
                ? "původní stav je potvrzen"
                : "aktuální stav není potvrzen jako náš zápis; automatická obnova nebyla provedena";
            throw new InvalidOperationException($"{request.Name}: read-back nepotvrdil změnu; {recovery}.");
        }
        ServiceCatalogService.InvalidateCache();
        return Task.FromResult(new WorkerAck());
    }
    public static async Task<string[]> SetServicesBatchAsync(ServiceBatchRequest request, CancellationToken token)
    {
        var result = await ServiceBatchExecution.RunAsync(request.Items,
            async (item, ct) => { await SetServiceAsync(item, ct).ConfigureAwait(false); },
            request.SkipMissing, token).ConfigureAwait(false);
        foreach (string name in result.Skipped)
            LogService.Info("services", "Recommended skipped uninstalled service: " + name);
        ServiceCatalogService.InvalidateCache();
        return result.Errors;
    }

    public static async Task<WorkerAck> RemovePackageAsync(DebloatPackageRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Enforce package protection in the privileged worker too. A stale
        // inventory or a direct worker request must not bypass the UI.
        string fullName = request.PackageFullName ?? string.Empty;
        int separator = fullName.IndexOf('_');
        if (separator <= 0 || separator == fullName.Length - 1)
            throw new InvalidOperationException("Neplatná identita balíčku; odebrání zablokováno.");
        if (InstalledAppService.IsProtectedPackageName(fullName[..separator]))
            throw new InvalidOperationException("Chráněný systémový balík nelze odebrat.");
        var pm = new PackageManager();
        // Revalidate the actual package at the privileged boundary rather
        // than trusting a possibly stale or fabricated UI inventory row.
        var package = InstalledAppService.FindRegisteredPackage(fullName, request.AllUsers);
        if (package is not { } actualPackage || actualPackage.IsFramework || actualPackage.IsResourcePackage ||
            InstalledAppService.IsProtectedPackageName(actualPackage.Name))
            throw new InvalidOperationException("Balík neexistuje nebo je chráněnou součástí Windows.");
        var deployment = request.AllUsers
            ? await pm.RemovePackageAsync(request.PackageFullName, RemovalOptions.RemoveForAllUsers).AsTask(token)
            : await pm.RemovePackageAsync(request.PackageFullName).AsTask(token);
        if (deployment.ExtendedErrorCode != null)
            throw new InvalidOperationException(deployment.ErrorText ?? deployment.ExtendedErrorCode.Message);
        bool stillInstalled = InstalledAppService.IsPackageRegistered(fullName, request.AllUsers);
        if (stillInstalled)
            throw new InvalidOperationException(request.AllUsers
                ? "Read-back stále vidí balík registrovaný alespoň pro jednoho uživatele."
                : "Read-back stále vidí balík jako nainstalovaný pro aktuálního uživatele.");
        return new WorkerAck();
    }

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
