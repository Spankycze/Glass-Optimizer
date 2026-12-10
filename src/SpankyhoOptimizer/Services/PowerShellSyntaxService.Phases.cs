using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class PowerShellSyntaxService
{

    internal static bool TryParseInProcessPhase(
        string assemblyPath, string path, out string? syntaxError,
        string fallbackMessage = "PowerShell syntax error.")
    {
        syntaxError = null;
        Assembly assembly;
        MethodInfo? method;
        try
        {
            assembly = Assembly.LoadFrom(assemblyPath);
            Type parser = assembly.GetType("System.Management.Automation.Language.Parser", throwOnError: true)!;
            method = parser.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "ParseFile" && m.GetParameters().Length == 3);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException
                                       or TypeLoadException or MissingMethodException or TypeInitializationException)
        {
            return false;
        }

        if (method is null)
            return false;

        object?[] arguments = { path, null, null };
        try
        {
            method.Invoke(null, arguments);
        }
        catch (Exception ex) when (ex is TargetInvocationException or InvalidOperationException
                                       or NotSupportedException or TypeInitializationException)
        {
            // The hosted parser can fail on its own infrastructure (missing satellite
            // resources, ETW provider). Out-of-process pwsh still validates strictly.
            return false;
        }

        if (arguments[2] is Array errors && errors.Length > 0)
        {
            object? first = errors.GetValue(0);
            syntaxError = first?.GetType().GetProperty("Message")?.GetValue(first)?.ToString()
                ?? fallbackMessage;
        }

        return true;
    }
}

