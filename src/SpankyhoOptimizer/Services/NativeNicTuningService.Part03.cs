using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{
    private static string PsQuote(string value) => "'" + value.Replace("'", "''") + "'";

    private static string PsLiteralPattern(string value) =>
        "([System.Management.Automation.WildcardPattern]::Escape(" + PsQuote(value) + "))";

    private static string RunNicMutationCommand(string script, int timeoutMs, CancellationToken token = default) => RunNicCommandCore(script, timeoutMs, token, true);

    private static string RunNicCommandCore(string script, int timeoutMs, CancellationToken token, bool waitForMutationSettlement)
    {
        token.ThrowIfCancellationRequested();
        string powershellExe = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell", "v1.0", "powershell.exe");
        var psi = new ProcessStartInfo
        {
            FileName = powershellExe, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("NIC command could not start.");
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        object outputGate = new();
        using var exited = new ManualResetEvent(false);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => { try { exited.Set(); } catch (ObjectDisposedException) { } };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) lock (outputGate) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (outputGate) stderr.AppendLine(e.Data); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        bool completed = process.HasExited ||
            WaitHandle.WaitAny([exited, token.WaitHandle], timeoutMs) == 0;
        if (!completed)
        {
            if (waitForMutationSettlement)
            {
                // A dispatched CIM write is not cancelled by terminating its client. Keep the mutation gate
                // until the provider call settles, then let the transaction restore and verify its snapshot.
                LogService.Info("nic", "NIC mutation deadline/cancellation reached; waiting for provider settlement before rollback.");
                process.WaitForExit();
            }
            else { try { process.Kill(entireProcessTree: true); } catch { } }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("NIC command timeout.");
        }
        process.WaitForExit();
        string stderrText;
        string stdoutText;
        lock (outputGate)
        {
            stderrText = stderr.ToString();
            stdoutText = stdout.ToString();
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderrText) ? "NIC command failed." : stderrText.Trim());
        return stdoutText;
    }

    private static void ApplyAdvancedPropertyWithCmdlet(string adapterName, string displayName, string displayValue, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(displayName))
            throw new InvalidOperationException("Missing adapter or property name.");
        RunNicMutationCommand("$ErrorActionPreference='Stop'; $p=Get-NetAdapterAdvancedProperty -Name " + PsLiteralPattern(adapterName) +
            " -AllProperties -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " -and $_.DisplayName -eq " + PsQuote(displayName) +
            " }; if (@($p).Count -ne 1) { throw 'NIC property identity is ambiguous or missing' }; " +
            "Set-NetAdapterAdvancedProperty -InputObject $p -DisplayValue " + PsQuote(displayValue) +
            " -NoRestart -ErrorAction Stop", 15000, token);
    }

    private static void RestartAdapterWithCmdlet(string adapterName, CancellationToken token = default)
    {
        FaultInjectionService.ThrowIfInjected("network.adapter-restart");
        RunNicMutationCommand("$ErrorActionPreference='Stop'; $a=Get-NetAdapter -Name " + PsLiteralPattern(adapterName) +
            " -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " }; if (@($a).Count -ne 1) { throw 'NIC adapter identity is ambiguous or missing' }; " +
            "Restart-NetAdapter -InputObject $a -Confirm:$false -ErrorAction Stop", 20000, token);
    }

    private static void ApplyRegistryValue(string path, string value, CancellationToken token = default) => ApplyRegistryValues(path, new[] { value }, token);

    private static void ApplyRegistryValues(string path, IReadOnlyList<string> values, CancellationToken token = default)
    {
        // NetAdapter CDXML requires CIM ModifyInstance operation options, unavailable through legacy WMI Put.
        using var prop = new ManagementObject(GetReadScope(), new ManagementPath(path), null);
        prop.Get();
        string adapterName = prop["Name"]?.ToString() ?? string.Empty;
        string keyword = prop["RegistryKeyword"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(adapterName) || string.IsNullOrWhiteSpace(keyword) || values.Count == 0)
            throw new InvalidOperationException("NIC snapshot is missing adapter, keyword or registry values.");
        // Match exact identity: driver keywords often contain literal wildcard characters.
        string script = "$ErrorActionPreference='Stop'; $p=Get-NetAdapterAdvancedProperty -Name " + PsLiteralPattern(adapterName) +
            " -AllProperties -ErrorAction Stop | Where-Object { $_.Name -eq " + PsQuote(adapterName) +
            " -and $_.RegistryKeyword -eq " + PsQuote(keyword) +
            " }; if (@($p).Count -ne 1) { throw 'NIC property identity is ambiguous or missing' }; " +
            "Set-NetAdapterAdvancedProperty -InputObject $p -RegistryValue @(" + string.Join(",", values.Select(PsQuote)) +
            ") -NoRestart -ErrorAction Stop";
        RunNicMutationCommand(script, 15000, token);
    }


    private static void WaitForLink(string name, CancellationToken token)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            token.ThrowIfCancellationRequested();
            int? state = RustNativeCore.TryGetNicMediaConnectState(name);
            if (state is null)
                throw new InvalidOperationException("NativeCore nevrátil stav odkazu adaptéru.");
            if (state == LinkQueryRejected)
                throw new InvalidOperationException("WMI provider odmítl dotaz na stav odkazu adaptéru.");
            // No row yet, or a property the provider did not fill in, is the
            // same "not Up" answer the previous enumeration produced.
            if (state == 1) return;
            Thread.Sleep(400);
        }
        throw new InvalidOperationException("Adaptér se po restartu nevrátil do stavu Up.");
    }


    private const string NativeUnavailableMessage = "native read unavailable";


    private static string FormatLink(long bitsPerSecond) => bitsPerSecond >= 1_000_000_000
        ? $"{bitsPerSecond / 1_000_000_000d:0.##} Gbps"
        : bitsPerSecond > 0 ? $"{bitsPerSecond / 1_000_000d:0.##} Mbps" : "Unknown";
}
