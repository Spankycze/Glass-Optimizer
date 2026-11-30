using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerShellCenterService
{
    public static async Task<string> InstallResourceAsync(string name, CancellationToken token = default)
    {
        string safe = (name ?? string.Empty).Replace("'", "''").Trim();
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        if (string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase))
            InvalidateWinGetClientAvailabilityCache();
        InvalidateStatusCache();
        return result;
    }

    public static async Task<string> UpdateResourceAsync(string name, CancellationToken token = default)
    {
        string safe = (name ?? string.Empty).Replace("'", "''").Trim();
        if (safe.Length == 0) throw new ArgumentException("Název modulu nesmí být prázdný.", nameof(name));
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop\n" +
            "$installed=$null\n" +
            "try { $installed=Get-InstalledPSResource -Name '" + safe + "' -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}\n" +
            "if($installed){\n" +
            "  Update-PSResource -Name '" + safe + "' -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet\n" +
            "} else {\n" +
            "  Install-PSResource -Name '" + safe + "' -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet\n" +
            "}\n" +
            "$m=Get-Module -ListAvailable -Name '" + safe + "' | Sort-Object Version -Descending | Select-Object -First 1\n" +
            "if(-not $m){ throw 'Modul po instalaci/aktualizaci nebyl nalezen.' }\n" +
            "\"$($m.Name) $($m.Version)\"";
        string result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(8), token).ConfigureAwait(false);
        if (string.Equals(safe, "Microsoft.WinGet.Client", StringComparison.OrdinalIgnoreCase))
            InvalidateWinGetClientAvailabilityCache();
        InvalidateStatusCache();
        return result;
    }

    public static async Task<string> UpdateManagedResourcesAsync(CancellationToken token = default)
    {
        await EnsurePSResourceGetAsync(token).ConfigureAwait(false);
        const string script = """
$ErrorActionPreference='Stop'
Import-Module Microsoft.PowerShell.PSResourceGet -ErrorAction Stop
$names=@('PSReadLine','PSScriptAnalyzer','Terminal-Icons','Microsoft.WinGet.Client','PSFzf','posh-git')
$out=@()
$errors=@()
foreach($name in $names){
  $m=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
  if(-not $m){ continue }
  try {
    $installed=$null
    try { $installed=Get-InstalledPSResource -Name $name -ErrorAction SilentlyContinue | Select-Object -First 1 } catch {}
    if($installed){
      Update-PSResource -Name $name -Scope CurrentUser -TrustRepository -AcceptLicense -Quiet
    } else {
      Install-PSResource -Name $name -Scope CurrentUser -Repository PSGallery -TrustRepository -AcceptLicense -Quiet
    }
    $n=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
    $out += "$name $($n.Version)"
  } catch {
    $errors += "$name ERROR: $($_.Exception.Message)"
  }
}
if($errors.Count){ throw ('Managed resource update failed: ' + ($errors -join '; ')) }
$out -join [Environment]::NewLine
""";
        string result = await RunPwshTextAsync(script, TimeSpan.FromMinutes(12), token).ConfigureAwait(false);
        InvalidateWinGetClientAvailabilityCache();
        InvalidateStatusCache();
        return result;
    }

    public static async Task<IReadOnlyList<PowerShellModuleStatus>> GetManagedModulesAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var cached = GetCachedModules();
        if (cached != null) return cached;
        await ModulesRefreshGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            cached = GetCachedModules();
            if (cached != null) return cached;
            int generation;
            lock (StatusCacheGate) generation = _cacheGeneration;
            var modules = await LoadManagedModulesFreshAsync(token).ConfigureAwait(false);
            lock (StatusCacheGate)
            {
                if (generation == _cacheGeneration)
                {
                    _modulesCache = modules;
                    _modulesCacheAtUtc = DateTime.UtcNow;
                }
            }
            return modules;
        }
        finally { ModulesRefreshGate.Release(); }
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>> LoadManagedModulesFreshAsync(CancellationToken token)
    {
        var native = await Task.Run(() => TryGetNativeManagedModulesAsync(token), token).ConfigureAwait(false);
        if (native != null)
        {
            Interlocked.Increment(ref _modulesNativeLoads);
            return native;
        }
        return await LoadManagedModulesWithPwshAsync(token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>?> TryGetNativeManagedModulesAsync(CancellationToken token)
    {
        string[]? paths = GetPowerShell7ModulePaths();
        if (paths == null || paths.Length == 0) return null;

        string[] names = ["PSReadLine", "Microsoft.PowerShell.PSResourceGet", "PSScriptAnalyzer",
            "Microsoft.WinGet.Client", "Terminal-Icons", "PSFzf", "posh-git"];
        string[]? versions = await TryReadModuleVersionsAsync(names, paths, token).ConfigureAwait(false);
        if (versions == null) return null;
        var list = new List<PowerShellModuleStatus>(names.Length);
        for (int i = 0; i < names.Length; i++)
        {
            bool installed = versions[i] != "Missing";
            list.Add(new PowerShellModuleStatus(names[i], installed ? versions[i] : string.Empty, installed));
        }
        return list;
    }

    private static async Task<IReadOnlyList<PowerShellModuleStatus>> LoadManagedModulesWithPwshAsync(CancellationToken token)
    {
        const string script = """
$ErrorActionPreference='SilentlyContinue'
$names=@('PSReadLine','Microsoft.PowerShell.PSResourceGet','PSScriptAnalyzer','Microsoft.WinGet.Client','Terminal-Icons','PSFzf','posh-git')
foreach($name in $names){
  $m=Get-Module -ListAvailable -Name $name | Sort-Object Version -Descending | Select-Object -First 1
  if($m){ "$name|$($m.Version)" } else { "$name|" }
}
""";
        string? text = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromSeconds(20), "Inventář PowerShell modulů překročil časový limit.", token).ConfigureAwait(false);
        if (text is null)
        {
            Interlocked.Increment(ref _modulesProcessLoads);
            text = await RunPwshTextAsync(script, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        }
        else
        {
            Interlocked.Increment(ref _modulesInProcessLoads);
        }
        var list = new List<PowerShellModuleStatus>();
        foreach (string line in text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = line.Split('|', 2);
            if (p.Length == 0) continue;
            string ver = p.Length > 1 ? p[1].Trim() : string.Empty;
            list.Add(new PowerShellModuleStatus(p[0].Trim(), ver, ver.Length > 0));
        }
        return list;
    }

    private static readonly SemaphoreSlim ScriptAnalysisGate = new(1, 1);
    private static readonly TimeSpan ScriptAnalysisTimeout = TimeSpan.FromMinutes(5);

    public static async Task<IReadOnlyList<ScriptHealthFinding>> AnalyzeScriptsAsync(
        string root,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return Array.Empty<ScriptHealthFinding>();

        var inProcess = await TryAnalyzeScriptsInProcessAsync(root, token).ConfigureAwait(false);
        if (inProcess != null) return inProcess;

        string safeRoot = root.Replace("'", "''");
        string script =
            "$ErrorActionPreference='Stop'\n" +
            "if(-not (Get-Module -ListAvailable PSScriptAnalyzer)){ throw 'PSScriptAnalyzer není nainstalovaný.' }\n" +
            "Import-Module PSScriptAnalyzer -ErrorAction Stop\n" +
            "$files=Get-ChildItem -LiteralPath '" + safeRoot + "' -Recurse -File -Include *.ps1,*.psm1,*.psd1 -ErrorAction SilentlyContinue\n" +
            "foreach($file in $files){ foreach($r in (Invoke-ScriptAnalyzer -Path $file.FullName -Severity Warning,Error -Recurse:$false)){ " +
            "$msg=($r.Message -replace '[\\r\\n|]',' '); " +
            "\"$($file.FullName)|$($r.Line)|$($r.Severity)|$($r.RuleName)|$msg\" } }";
        string text = await RunPwshTextAsync(script, ScriptAnalysisTimeout, token).ConfigureAwait(false);
        var list = new List<ScriptHealthFinding>();
        foreach (string line in text.Replace("\r", string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = line.Split('|', 5);
            if (p.Length < 5) continue;
            _ = int.TryParse(p[1], out int lineNo);
            list.Add(new ScriptHealthFinding(p[0], lineNo, p[2], p[3], p[4]));
        }
        return list;
    }

    private static async Task<IReadOnlyList<ScriptHealthFinding>?> TryAnalyzeScriptsInProcessAsync(
        string root, CancellationToken token)
    {
        await ScriptAnalysisGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => TryAnalyzeScriptsInProcess(root, token), token).ConfigureAwait(false);
        }
        finally { ScriptAnalysisGate.Release(); }
    }

    private static IReadOnlyList<ScriptHealthFinding>? TryAnalyzeScriptsInProcess(
        string root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string? parserPath = PowerShellSyntaxService.ResolveParserAssembly();
        if (parserPath is null) return null;
        string? analyzerBinary = ResolveScriptAnalyzerBinary(parserPath, token);
        if (analyzerBinary is null) return null;

        Assembly? automation = null;
        Assembly? analyzer = null;
        object? runspace = null;
        object? ps = null;
        PropertyInfo? helperInstance = null;
        PropertyInfo? commandCache = null;
        bool analyzerInvoked = false;
        int completedFiles = 0;
        using var timeout = new CancellationTokenSource(ScriptAnalysisTimeout);
        try
        {
            automation = Assembly.LoadFrom(parserPath);
            Type stateType = automation.GetType("System.Management.Automation.Runspaces.InitialSessionState", true)!;
            object state = InvokePowerShellMethod(stateType, "CreateDefault2")!;
            InvokePowerShellMethod(state, "ImportPSModule", (object)new[] { analyzerBinary });
            Type runspaceFactory = automation.GetType("System.Management.Automation.Runspaces.RunspaceFactory", true)!;
            runspace = InvokePowerShellMethod(runspaceFactory, "CreateRunspace", state)!;
            InvokePowerShellMethod(runspace, "Open");

            analyzer = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Microsoft.Windows.PowerShell.ScriptAnalyzer", StringComparison.Ordinal));
            if (analyzer is null) return null;
            Type helperType = analyzer.GetType("Microsoft.Windows.PowerShell.ScriptAnalyzer.Helper", true)!;
            helperInstance = helperType.GetProperty("Instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            commandCache = helperType.GetProperty("CommandInfoCache", BindingFlags.NonPublic | BindingFlags.Instance);
            if (helperInstance is null || !helperInstance.CanWrite || commandCache is null ||
                !typeof(IDisposable).IsAssignableFrom(commandCache.PropertyType))
                return null;

            Type powershellType = automation.GetType("System.Management.Automation.PowerShell", true)!;
            ps = InvokePowerShellMethod(powershellType, "Create")!;
            powershellType.GetProperty("Runspace")!.SetValue(ps, runspace);
            object commands = GetPowerShellProperty(ps, "Commands")!;
            MethodInfo stop = powershellType.GetMethod("Stop", Type.EmptyTypes)
                ?? throw new MissingMethodException("System.Management.Automation.PowerShell.Stop");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            using var registration = linked.Token.Register(() =>
            {
                try { stop.Invoke(ps, null); }
                catch (Exception) { }
            });

            var findings = new List<ScriptHealthFinding>();
            foreach (string file in EnumerateScriptFiles(root, token))
            {
                token.ThrowIfCancellationRequested();
                InvokePowerShellMethod(commands, "Clear");
                object command = InvokePowerShellMethod(commands, "AddCommand", "Invoke-ScriptAnalyzer")!;
                InvokePowerShellMethod(command, "AddParameter", "Path", file);
                InvokePowerShellMethod(command, "AddParameter", "Severity", (object)new[] { "Warning", "Error" });
                InvokePowerShellMethod(command, "AddParameter", "Recurse", false);
                analyzerInvoked = true;
                var results = (System.Collections.IEnumerable)InvokePowerShellMethod(ps, "Invoke")!;
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException("Analýza PowerShell skriptů překročila časový limit.");
                token.ThrowIfCancellationRequested();
                if ((bool)GetPowerShellProperty(ps, "HadErrors")!)
                {
                    object streams = GetPowerShellProperty(ps, "Streams")!;
                    var errors = (System.Collections.IEnumerable)GetPowerShellProperty(streams, "Error")!;
                    string message = string.Join(Environment.NewLine, errors.Cast<object>().Select(e => e.ToString()));
                    throw new InvalidOperationException(CleanPowerShellMessage(message));
                }

                foreach (object result in results)
                {
                    object? record = GetPowerShellProperty(result, "BaseObject");
                    if (record?.GetType().FullName != "Microsoft.Windows.PowerShell.ScriptAnalyzer.Generic.DiagnosticRecord")
                        continue;
                    object? extent = GetPowerShellProperty(record, "Extent");
                    int line = extent is null ? 0 : Convert.ToInt32(GetPowerShellProperty(extent, "StartLineNumber"));
                    string message = (GetPowerShellProperty(record, "Message") as string ?? string.Empty)
                        .Replace('\r', ' ').Replace('\n', ' ').Replace('|', ' ');
                    string severity = GetPowerShellProperty(record, "Severity")?.ToString() ?? string.Empty;
                    string rule = GetPowerShellProperty(record, "RuleName") as string ?? string.Empty;
                    findings.Add(new ScriptHealthFinding(file, line, severity, rule, message));
                }
                completedFiles++;
            }
            if (timeout.IsCancellationRequested)
                throw new TimeoutException("Analýza PowerShell skriptů překročila časový limit.");
            token.ThrowIfCancellationRequested();
            return findings;
        }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException) { throw; }
        catch (Exception ex) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Analýza PowerShell skriptů překročila časový limit.", ex);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        catch (Exception) when (completedFiles == 0) { return null; }
        finally
        {
            try { (ps as IDisposable)?.Dispose(); }
            finally
            {
                try
                {
                    if (analyzerInvoked)
                        DisposeScriptAnalyzerCache(analyzer, helperInstance, commandCache);
                }
                finally { (runspace as IDisposable)?.Dispose(); }
            }
        }
    }

    private static string? ResolveScriptAnalyzerBinary(string parserPath, CancellationToken token)
    {
        const string moduleName = "PSScriptAnalyzer";
        const string binaryName = "Microsoft.Windows.PowerShell.ScriptAnalyzer.dll";
        string parserRoot = Path.GetDirectoryName(parserPath)!;
        string userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PowerShell", "Modules");
        string[] roots = GetConfiguredPowerShellModulePaths()
            .Concat([Path.Combine(parserRoot, "Modules"), userRoot])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Version? bestVersion = null;
        string? bestDirectory = null;
        foreach (string root in roots)
        {
            token.ThrowIfCancellationRequested();
            string moduleDirectory = Path.Combine(root, moduleName);
            if (!Directory.Exists(moduleDirectory)) continue;
            foreach (string child in Directory.EnumerateDirectories(moduleDirectory))
            {
                token.ThrowIfCancellationRequested();
                if (!Version.TryParse(Path.GetFileName(child), out Version? version) ||
                    !File.Exists(Path.Combine(child, moduleName + ".psd1")))
                    continue;
                if (bestVersion is null || version > bestVersion)
                {
                    bestVersion = version;
                    bestDirectory = child;
                }
            }

            string unversioned = Path.Combine(moduleDirectory, moduleName + ".psd1");
            if (!File.Exists(unversioned)) continue;
            string? declared = ReadDeclaredModuleVersion(unversioned);
            if (Version.TryParse(declared, out Version? unversionedVersion) &&
                (bestVersion is null || unversionedVersion > bestVersion))
            {
                bestVersion = unversionedVersion;
                bestDirectory = moduleDirectory;
            }
        }
        if (bestDirectory is null) return null;

        int major = FileVersionInfo.GetVersionInfo(parserPath).ProductMajorPart;
        if (major <= 0) major = 7;
        string versionedBinary = Path.Combine(bestDirectory, "PSv" + major, binaryName);
        if (File.Exists(versionedBinary)) return versionedBinary;
        string rootBinary = Path.Combine(bestDirectory, binaryName);
        return File.Exists(rootBinary) ? rootBinary : null;
    }

    private static string? ReadDeclaredModuleVersion(string manifestPath)
    {
        try
        {
            string data = File.ReadAllText(manifestPath);
            var match = System.Text.RegularExpressions.Regex.Match(data,
                @"(?im)^\s*ModuleVersion\s*=\s*['""](?<version>\d+(?:\.\d+){1,3})['""]");
            return match.Success ? match.Groups["version"].Value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<string> EnumerateScriptFiles(string root, CancellationToken token)
    {
        var files = new List<string>();
        EnumerateScriptFilesInto(root, files, token);
        return files;
    }

    private static void EnumerateScriptFilesInto(string directory, List<string> files, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileSystemInfo[] children;
        try
        {
            children = new DirectoryInfo(directory).EnumerateFileSystemInfos()
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (FileSystemInfo child in children)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if ((child.Attributes & FileAttributes.Hidden) != 0)
                    continue;
                if ((child.Attributes & FileAttributes.Directory) != 0 &&
                    (child.Attributes & FileAttributes.ReparsePoint) == 0)
                    EnumerateScriptFilesInto(child.FullName, files, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (FileSystemInfo child in children)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if ((child.Attributes & (FileAttributes.Hidden | FileAttributes.Directory)) != 0)
                    continue;
                string extension = Path.GetExtension(child.Name);
                if (extension.Equals(".ps1", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".psm1", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".psd1", StringComparison.OrdinalIgnoreCase))
                    files.Add(child.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static object? InvokePowerShellMethod(object target, string name, params object?[] arguments)
    {
        Type type = target as Type ?? target.GetType();
        MethodInfo method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Single(m => m.Name == name && !m.IsGenericMethodDefinition && m.GetParameters().Length == arguments.Length &&
                         m.GetParameters().Zip(arguments).All(p => p.Second is null || p.First.ParameterType.IsInstanceOfType(p.Second)));
        try
        {
            return method.Invoke(target is Type ? null : target, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static object? GetPowerShellProperty(object target, string name) =>
        target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(target);

    private static void DisposeScriptAnalyzerCache(
        Assembly? analyzer, PropertyInfo? helperInstance, PropertyInfo? commandCache)
    {
        if (analyzer is null || helperInstance is null || commandCache is null) return;
        try
        {
            object? helper = helperInstance.GetValue(null);
            object? cache = helper is null ? null : commandCache.GetValue(helper);
            (cache as IDisposable)?.Dispose();
        }
        catch (Exception)
        {
        }
        finally
        {
            try { helperInstance.SetValue(null, null); }
            catch (Exception) { }
        }
    }

    public static async Task<string> EnsurePSReadLineAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSReadLine", token).ConfigureAwait(false);

    public static async Task<string> EnsureWinGetClientAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("Microsoft.WinGet.Client", token).ConfigureAwait(false);

    public static async Task<string> EnsurePSScriptAnalyzerAsync(CancellationToken token = default) =>
        await InstallOrUpdateResourceAsync("PSScriptAnalyzer", token).ConfigureAwait(false);

    public static async Task<string> EnsureTerminalIconsAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("Terminal-Icons", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module Terminal-Icons -ErrorAction SilentlyContinue"), "Terminal-Icons");
        return result;
    }

    public static async Task<string> EnsurePSFzfAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("PSFzf", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module PSFzf -ErrorAction SilentlyContinue"), "PSFzf");
        return result;
    }

    public static async Task<string> EnsurePoshGitAsync(CancellationToken token = default)
    {
        string result = await InstallOrUpdateResourceAsync("posh-git", token).ConfigureAwait(false);
        EnsureProfileLine(DeferredProfileLine("Import-Module posh-git -ErrorAction SilentlyContinue"), "posh-git");
        return result;
    }

    public static void EnableZoxideInProfile()
    {
        const string command = "$cache=Join-Path $env:LOCALAPPDATA 'SpankyhoOptimizer\\Cache\\zoxide-init.ps1'; if(Test-Path -LiteralPath $cache){. $cache}else{$z=Get-Command zoxide -ErrorAction SilentlyContinue;if($z){New-Item -ItemType Directory -Force -Path (Split-Path -Parent $cache)|Out-Null;& $z.Source init powershell | Set-Content -LiteralPath $cache -Encoding utf8;. $cache}}";
        EnsureProfileLine(DeferredProfileLine(command), "zoxide");
    }

    private static async Task<string> InstallOrUpdateResourceAsync(string name, CancellationToken token)
    {
        var modules = await GetManagedModulesAsync(token).ConfigureAwait(false);
        bool installed = modules.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && x.Installed);
        return installed
            ? await UpdateResourceAsync(name, token).ConfigureAwait(false)
            : await InstallResourceAsync(name, token).ConfigureAwait(false);
    }

    public static async Task<string> EnsureOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "install --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        if (!result.Success && result.ExitCode != unchecked((int)0x8A15002B))
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh připraven." : result.StdOut.Trim();
    }

    public static async Task<string> UpdateOhMyPoshAsync(CancellationToken token = default)
    {
        var result = await UnelevatedProcessRunner.RunAsync(
            "winget.exe",
            "upgrade --id JanDeDobbeleer.OhMyPosh --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity",
            TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException((result.StdErr + result.StdOut).Trim());
        return string.IsNullOrWhiteSpace(result.StdOut) ? "Oh My Posh aktualizován." : result.StdOut.Trim();
    }

    public static void EnableOhMyPoshInProfile(string themePath = "")
    {
        string command = string.IsNullOrWhiteSpace(themePath)
            ? "oh-my-posh init pwsh | Invoke-Expression"
            : $"oh-my-posh init pwsh --config '{themePath.Replace("'", "''")}' | Invoke-Expression";
        EnsureProfileLine(DeferredProfileLine(command), "OhMyPosh");
    }

    private static string DeferredProfileLine(string command)
    {
        string escaped = command.Replace("'", "''", StringComparison.Ordinal);
        return $"Register-EngineEvent -SourceIdentifier PowerShell.OnIdle -MaxTriggerCount 1 -Action {{ Invoke-Expression '{escaped}' }} | Out-Null";
    }

    private static void EnsureProfileLine(string line, string tag)
    {
        string profile = PowerShell7ProfilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
        string existing = File.Exists(profile) ? File.ReadAllText(profile) : string.Empty;
        string marker = $"# Spankyho:{tag}";

        int markerIndex = existing.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex >= 0)
        {
            int lineStart = existing.IndexOf('\n', markerIndex);
            if (lineStart < 0)
            {
                File.WriteAllText(profile, existing.TrimEnd() + Environment.NewLine + line + Environment.NewLine,
                    new UTF8Encoding(false));
                return;
            }

            lineStart++;
            int lineEnd = existing.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = existing.Length;
            string current = existing[lineStart..lineEnd].TrimEnd('\r');
            if (string.Equals(current, line, StringComparison.Ordinal)) return;

            string updated = existing[..lineStart] + line +
                (lineEnd < existing.Length ? existing[lineEnd..] : Environment.NewLine);
            File.WriteAllText(profile, updated, new UTF8Encoding(false));
            return;
        }

        string append = $"{Environment.NewLine}{marker}{Environment.NewLine}{line}{Environment.NewLine}";
        File.AppendAllText(profile, append, new UTF8Encoding(false));
    }

    public static int ApplyFastStartupProfile()
    {
        string profile = PowerShell7ProfilePath;
        if (!File.Exists(profile)) return 0;

        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) File.Copy(profile, backup, false);

        string text = File.ReadAllText(profile);
        int removed = 0;
        foreach (string tag in new[] { "OhMyPosh", "Terminal-Icons", "PSFzf", "posh-git", "zoxide" })
        {
            string marker = "# Spankyho:" + tag;
            int start = text.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) continue;
            int end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            else
            {
                int second = text.IndexOf('\n', end + 1);
                end = second < 0 ? text.Length : second + 1;
            }
            text = text.Remove(start, end - start);
            removed++;
        }

        if (removed > 0)
            File.WriteAllText(profile, text.TrimEnd() + Environment.NewLine, new UTF8Encoding(false));
        return removed;
    }

    public static bool RestoreFastStartupProfileBackup()
    {
        string profile = PowerShell7ProfilePath;
        string backup = profile + ".spanky-startup.backup";
        if (!File.Exists(backup)) return false;
        File.Copy(backup, profile, true);
        return true;
    }

    public static async Task<string> TestWinGetClientAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        const string script = """
$ErrorActionPreference='Stop'
Import-Module Microsoft.WinGet.Client -ErrorAction Stop
$u=@(Get-WinGetPackage | Where-Object IsUpdateAvailable)
"Microsoft.WinGet.Client OK | updates=$($u.Count)"
""";
        string? inProcess = await TryRunScriptInProcessAsync(
            script, TimeSpan.FromMinutes(3), "Test WinGet klienta překročil časový limit.", token).ConfigureAwait(false);
        if (inProcess is not null) return inProcess;
        return await RunPwshTextAsync(script, TimeSpan.FromMinutes(3), token).ConfigureAwait(false);
    }

    private static readonly object PowerShellAssemblyResolverGate = new();
    private static string? _powerShellAssemblyResolverRoot;

    private static void EnsurePowerShellAssemblyResolver(string parserRoot)
    {
        lock (PowerShellAssemblyResolverGate)
        {
            if (_powerShellAssemblyResolverRoot is null)
            {
                AssemblyLoadContext.Default.Resolving += (context, name) =>
                {
                    string? root = _powerShellAssemblyResolverRoot;
                    if (root is null) return null;
                    string candidate = Path.Combine(root, name.Name + ".dll");
                    return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
                };
            }
            _powerShellAssemblyResolverRoot = parserRoot;
        }
    }

    internal static async Task<string?> TryRunScriptInProcessAsync(
        string script, TimeSpan timeout, string timeoutMessage, CancellationToken token,
        bool allowErrors = false)
    {
        token.ThrowIfCancellationRequested();
        return await Task.Run(
            () => TryRunScriptInProcess(script, timeout, timeoutMessage, token, allowErrors), token).ConfigureAwait(false);
    }

    private static string? TryRunScriptInProcess(
        string script, TimeSpan timeout, string timeoutMessage, CancellationToken token,
        bool allowErrors = false)
    {
        token.ThrowIfCancellationRequested();
        string? parserPath = PowerShellSyntaxService.ResolveParserAssembly();
        if (parserPath is null) return null;

        Assembly? automation = null;
        object? runspace = null;
        object? ps = null;
        using var timeoutSource = new CancellationTokenSource(timeout);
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

    public static async Task<bool> IsWinGetClientAvailableAsync(CancellationToken token = default)
    {
        if (_winGetClientAvailable.HasValue &&
            DateTime.UtcNow - _winGetClientAvailableAtUtc < WinGetClientAvailabilityTtl)
            return _winGetClientAvailable.Value;

        await WinGetClientStatusGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_winGetClientAvailable.HasValue &&
                DateTime.UtcNow - _winGetClientAvailableAtUtc < WinGetClientAvailabilityTtl)
                return _winGetClientAvailable.Value;

            bool available;
            string[]? paths = GetPowerShell7ModulePaths();
            string[]? versions = paths == null
                ? null
                : await Task.Run(
                    () => TryReadModuleVersionsAsync(["Microsoft.WinGet.Client"], paths, token),
                    token).ConfigureAwait(false);
            if (versions != null)
            {
                available = versions[0] != "Missing";
            }
            else
            {
                const string script = """
$ErrorActionPreference='SilentlyContinue'
$m=Get-Module -ListAvailable Microsoft.WinGet.Client | Sort-Object Version -Descending | Select-Object -First 1
if($m){ '1' } else { '0' }
""";
                string? text = await TryRunScriptInProcessAsync(
                    script, TimeSpan.FromSeconds(15), "Kontrola WinGet klienta překročila časový limit.", token).ConfigureAwait(false);
                // If native/managed discovery and the in-process query are both
                // unavailable, fail closed instead of starting another pwsh process.
                available = text?.Trim() == "1";
            }
            _winGetClientAvailable = available;
            _winGetClientAvailableAtUtc = DateTime.UtcNow;
            return _winGetClientAvailable.Value;
        }
        finally
        {
            WinGetClientStatusGate.Release();
        }
    }

    public static void InvalidateWinGetClientAvailabilityCache()
    {
        _winGetClientAvailable = null;
        _winGetClientAvailableAtUtc = default;
    }

    public static string RunProfileIdempotencySmoke()
    {
        string profile = PowerShell7ProfilePath;
        bool existed = File.Exists(profile);
        string original = existed ? File.ReadAllText(profile) : string.Empty;
        var options = new PsReadLineProfileOptions(
            "Windows", "History", "ListView", 10000,
            true, true, true, true, true);
        try
        {
            ApplyPsReadLineProfile(options);
            string first = File.ReadAllText(profile);
            ApplyPsReadLineProfile(options);
            string second = File.ReadAllText(profile);
            if (!string.Equals(first, second, StringComparison.Ordinal))
                throw new InvalidOperationException("Opakované použití stejného PowerShell profilu změnilo obsah.");
            return "SHELL_SETUP_IDEMPOTENCY_SMOKE_OK bytes=" + Encoding.UTF8.GetByteCount(second);
        }
        finally
        {
            try
            {
                if (existed)
                    File.WriteAllText(profile, original, new UTF8Encoding(false));
                else if (File.Exists(profile))
                    File.Delete(profile);
            }
            catch (Exception ex)
            {
                LogService.Error("shell", "Idempotency smoke profile restore failed", ex);
            }
        }
    }
}
