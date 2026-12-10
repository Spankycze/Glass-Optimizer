using System.Reflection;
using System.Runtime.Loader;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{

    private static string? TryRunScriptInProcessPhase(string script, string timeoutMessage, CancellationToken token, bool allowErrors, string? parserPath, Assembly? automation, object? runspace, object? ps, System.Threading.CancellationTokenSource timeoutSource)
    {
        try
        {
            string parserRoot = Path.GetDirectoryName(parserPath)!;
            EnsurePowerShellAssemblyResolver(parserRoot);
            automation = Assembly.LoadFrom(parserPath);
            Type stateType = automation.GetType("System.Management.Automation.Runspaces.InitialSessionState", true)!;
            object state = InvokePowerShellMethod(stateType, "CreateDefault2")!;
            string userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "PowerShell", "Modules");
            string[] modulePaths = new[] { Path.Combine(parserRoot, "Modules") }
                .Concat(GetConfiguredPowerShellModulePaths())
                .Concat([userRoot])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            object environment = GetPowerShellProperty(state, "EnvironmentVariables")
                ?? throw new MissingMemberException("InitialSessionState.EnvironmentVariables");
            Type entryType = automation.GetType("System.Management.Automation.Runspaces.SessionStateVariableEntry", true)!;
            object entry = Activator.CreateInstance(entryType, "PSModulePath",
                string.Join(Path.PathSeparator, modulePaths), "PowerShell module discovery")!;
            InvokePowerShellMethod(environment, "Add", entry);

            Type runspaceFactory = automation.GetType("System.Management.Automation.Runspaces.RunspaceFactory", true)!;
            runspace = InvokePowerShellMethod(runspaceFactory, "CreateRunspace", state)!;
            InvokePowerShellMethod(runspace, "Open");
            Type powershellType = automation.GetType("System.Management.Automation.PowerShell", true)!;
            ps = InvokePowerShellMethod(powershellType, "Create")!;
            powershellType.GetProperty("Runspace")!.SetValue(ps, runspace);
            MethodInfo stop = powershellType.GetMethod("Stop", Type.EmptyTypes)
                ?? throw new MissingMethodException("System.Management.Automation.PowerShell.Stop");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeoutSource.Token);
            using var registration = linked.Token.Register(() =>
            {
                try { stop.Invoke(ps, null); }
                catch (Exception) { }
            });

            InvokePowerShellMethod(ps, "AddScript", script);
            var results = (System.Collections.IEnumerable)InvokePowerShellMethod(ps, "Invoke")!;
            if (timeoutSource.IsCancellationRequested)
                throw new TimeoutException(timeoutMessage);
            token.ThrowIfCancellationRequested();
            if ((bool)GetPowerShellProperty(ps, "HadErrors")! && !allowErrors)
                return null;

            var output = new List<string>();
            foreach (object result in results)
            {
                object? value = GetPowerShellProperty(result, "BaseObject") ?? result;
                output.Add(value?.ToString() ?? string.Empty);
            }
            return CleanPowerShellMessage(string.Join(Environment.NewLine, output));
        }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException) { throw; }
        catch (Exception ex) when (timeoutSource.IsCancellationRequested)
        {
            throw new TimeoutException(timeoutMessage, ex);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try { (ps as IDisposable)?.Dispose(); }
            finally { (runspace as IDisposable)?.Dispose(); }
        }
    }
}
