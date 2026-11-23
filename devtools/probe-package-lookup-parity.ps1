# Dávka 86: the Debloater read-back must prove a removal from one exact package
# identity, not by enumerating every package of every user. This probe compares
# the targeted deployment queries with the full enumerations over the identities
# a removal actually produces: current registrations, every AppModel Repository
# key (including stale versions whose package is no longer registered), the same
# identities in another case, and version-bumped names that never existed.
# Read-only; never removes anything. Run under pwsh 7.
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'Temp\spanky-pfn-probe'
Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $dir | Out-Null

@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0-windows10.0.26100.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>pfnprobe</AssemblyName>
  </PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $dir 'pfnprobe.csproj') -Encoding utf8

@'
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Windows.Management.Deployment;

var sb = new StringBuilder();
void L(string s) { sb.AppendLine(s); Console.WriteLine(s); }
string outPath = Path.Combine(AppContext.BaseDirectory, "result.txt");
var pm = new PackageManager();
using (var id = WindowsIdentity.GetCurrent())
    L("ADMIN " + new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator));

var cmp = StringComparer.OrdinalIgnoreCase;
var machine = new HashSet<string>(cmp);
var user = new HashSet<string>(cmp);
var sw = new Stopwatch();

try
{
    sw.Restart();
    foreach (var p in pm.FindPackages()) machine.Add(p.Id.FullName);
    sw.Stop();
    L($"MACHINE_FULL count={machine.Count} ms={sw.Elapsed.TotalMilliseconds:F1}");
}
catch (Exception ex) { L("MACHINE_FULL_ERROR " + ex.GetType().Name + " - needs elevation"); }

try
{
    sw.Restart();
    foreach (var p in pm.FindPackagesForUser(string.Empty)) user.Add(p.Id.FullName);
    sw.Stop();
    L($"USER_FULL count={user.Count} ms={sw.Elapsed.TotalMilliseconds:F1}");
}
catch (Exception ex) { L("USER_FULL_ERROR " + ex.GetType().Name); }

var repoKeys = new HashSet<string>(cmp);
using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64)
    .OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages", false))
{
    if (root != null)
        foreach (string name in root.GetSubKeyNames()) repoKeys.Add(name);
}
L($"REPOSITORY_KEYS count={repoKeys.Count}");

string BumpVersion(string pfn)
{
    string[] part = pfn.Split('_');
    if (part.Length < 4) return pfn + "_9999";
    string[] v = part[1].Split('.');
    if (v.Length != 4 || !int.TryParse(v[3], out int rev)) return pfn + "_9999";
    part[1] = $"{v[0]}.{v[1]}.{v[2]}.{rev + 1}";
    return string.Join("_", part);
}

var candidates = new List<string>();
candidates.AddRange(machine);
candidates.AddRange(user);
candidates.AddRange(repoKeys);
foreach (string p in machine.Take(40)) candidates.Add(BumpVersion(p));
foreach (string p in repoKeys.Except(machine, cmp).Take(40)) candidates.Add(BumpVersion(p));
candidates = candidates.Distinct(cmp).ToList();
foreach (string p in machine.Take(40)) { candidates.Add(p.ToLowerInvariant()); candidates.Add(p.ToUpperInvariant()); }
foreach (string p in user.Take(20)) candidates.Add(p.ToLowerInvariant());
L($"CANDIDATES count={candidates.Count}");

var machineDiff = new List<string>();
var userDiff = new List<string>();
int errors = 0;

sw.Restart();
foreach (string c in candidates)
{
    try
    {
        bool actual = pm.FindPackage(c) != null;
        if (actual != machine.Contains(c))
            machineDiff.Add((actual ? "FALSE_POSITIVE " : "FALSE_NEGATIVE ") + c);
    }
    catch (Exception ex) { errors++; if (errors <= 3) machineDiff.Add("ERROR " + ex.GetType().Name + " " + c); }
}
sw.Stop();
L($"TARGETED_MACHINE calls={candidates.Count} ms={sw.Elapsed.TotalMilliseconds:F1} " +
  $"usPerCall={sw.Elapsed.TotalMilliseconds * 1000 / candidates.Count:F1} differences={machineDiff.Count}");
foreach (string d in machineDiff.Take(10)) L("  MDIFF " + d);

sw.Restart();
foreach (string c in candidates)
{
    try
    {
        bool actual = pm.FindPackageForUser(string.Empty, c) != null;
        if (actual != user.Contains(c))
            userDiff.Add((actual ? "FALSE_POSITIVE " : "FALSE_NEGATIVE ") + c);
    }
    catch (Exception ex) { errors++; if (errors <= 3) userDiff.Add("ERROR " + ex.GetType().Name + " " + c); }
}
sw.Stop();
L($"TARGETED_USER calls={candidates.Count} ms={sw.Elapsed.TotalMilliseconds:F1} " +
  $"usPerCall={sw.Elapsed.TotalMilliseconds * 1000 / candidates.Count:F1} differences={userDiff.Count}");
foreach (string d in userDiff.Take(10)) L("  UDIFF " + d);

L($"STALE_KEYS_WITHOUT_REGISTRATION count={repoKeys.Except(machine, cmp).Count()}");
L((machineDiff.Count == 0 && userDiff.Count == 0 && errors == 0)
    ? "PFN_LOOKUP_PARITY_OK" : "PFN_LOOKUP_PARITY_FAILED");
File.WriteAllText(outPath, sb.ToString());
'@ | Set-Content -LiteralPath (Join-Path $dir 'Program.cs') -Encoding utf8

Push-Location $dir
try { dotnet build -c Release -v q --nologo | Out-Null }
finally { Pop-Location }
$exe = Join-Path $dir 'bin\Release\net11.0-windows10.0.26100.0\pfnprobe.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'probe build produced no executable' }
Start-Process -FilePath $exe -Verb RunAs -Wait
Start-Sleep -Milliseconds 500
$result = Get-Content -LiteralPath (Join-Path (Split-Path -LiteralPath $exe) 'result.txt')
$result | ForEach-Object { Write-Host $_ }
$flat = $result -join "`n"
if ($flat -notmatch 'PFN_LOOKUP_PARITY_OK') { throw 'Targeted package lookup differs from the full enumeration.' }
if ($flat -notmatch 'ADMIN True') { throw 'Machine-wide parity needs the elevated boundary the worker runs under.' }
Write-Host 'PFN_PROBE_DONE'
