using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Xml;
using Microsoft.Win32;

namespace SpankyhoOptimizer.ModernSetup;

internal static partial class Program
{
	internal const string AppName = "Glass Optimizer";

	internal static readonly string Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    internal static readonly string DisplayVersion = typeof(Program).Assembly.GetName().Version is Version v
        ? $"{v.Major}.{v.Minor}" : "0.0";

	// The payload is framework-dependent on Microsoft.NETCore.App at the major kept
	// in InstallerPrerequisites.RequiredRuntimeMajor. The plain .NET Runtime is that
	// dependency; the WindowsDesktop installer would add a framework the installed
	// application never resolves and still leave the required one missing.
	// Pinned official Microsoft x64 release of that major; the SHA-512 was measured
	// from the downloaded binary (32 924 288 bytes, builds.dotnet.microsoft.com).
	// Named "Release", not "Version": the release gate forbids any
	// `Version = "d.d.d"` literal in this file so the installer cannot drift from
	// Directory.Build.props, and the third-party package pin is a different fact.
	internal const string DotNetRuntimeRelease = "11.0.0";

	// The segment name in the Microsoft download tree ("Runtime"), not the
	// framework identifier; the test pins its major to RequiredRuntimeMajor.
	internal static string DotNetUrl =>
		"https://builds.dotnet.microsoft.com/dotnet/Runtime/" + DotNetRuntimeRelease +
		"/dotnet-runtime-" + DotNetRuntimeRelease + "-win-x64.exe";

	internal const string DotNetSha512 = "748f5d9613c5de1b41d2eb65021c629671c23ee4e3bb5073131516387d6b5cea656cd22a605055da3a8df2b67704b0d1dd3d3ca8a9c4d8a0c22a63431c028a41";

	internal const string WebView2Url = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

	internal static int UpdateFromPid { get; private set; }

	internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Spankyho Optimizer");

	// Fixture/test switches can extract, overwrite or recursively delete paths.
	// They are permitted ONLY under this process's disposable TEMP tree, never
	// against the user's real Program Files / ProgramData installation.
	private static bool IsIsolatedTestDestination(string candidate)
	{
		try
		{
			string full = Path.GetFullPath(candidate)
				.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			static bool Below(string path, string root)
			{
				string prefix = Path.GetFullPath(root)
					.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
					+ Path.DirectorySeparatorChar;
				return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
			}
			static bool HasNoReparseParents(string candidate)
			{
				// Lexically safe paths can still escape through an NTFS junction or
				// symlink. Inspect every existing ancestor, including the TEMP root,
				// before running fixture modes with elevated installer privileges.
				for (string? cursor = candidate; !string.IsNullOrWhiteSpace(cursor);
					cursor = Path.GetDirectoryName(cursor))
				{
					try
					{
						FileAttributes attributes = File.GetAttributes(cursor);
						if ((attributes & FileAttributes.ReparsePoint) != 0 ||
							(attributes & FileAttributes.Directory) == 0)
							return false;
					}
					catch (FileNotFoundException) { /* Future child, check its parent. */ }
					catch (DirectoryNotFoundException) { /* Future child. */ }
				}
				return true;
			}
			if (!HasNoReparseParents(full)) return false;
			if (Below(full, Path.GetTempPath())) return true;
			// The installer requires elevation. UAC can reset TEMP to a different
			// directory than the unprivileged build process. Accept ONLY the
			// explicitly configured Dev Drive build TEMP location as a second root;
			// never allow arbitrary caller-provided paths or Program Files/Data.
			string? drive = Environment.GetEnvironmentVariable("SPANKY_DEV_DRIVE",
				EnvironmentVariableTarget.User);
			if (!string.IsNullOrWhiteSpace(drive))
			{
				string trimmed = drive.Trim().TrimEnd('\\', '/');
				if (trimmed.Length == 2 && char.IsLetter(trimmed[0]) && trimmed[1] == ':')
				{
					string devTemp = Path.Combine(trimmed + "\\", "SpankyDevCache",
						"SpankyhoOptimizer", "Temp");
					if (Below(full, devTemp)) return true;
				}
			}
			return false;
		}
		catch { return false; }
	}

	// Test-release extraction must never purge a caller-owned existing TEMP
	// folder. Unlike production recovery, the fixture gets a fresh unique root.
	internal static bool IsFreshIsolatedReleaseBundleDestination(string candidate) =>
		IsIsolatedTestDestination(candidate) &&
		!Directory.Exists(candidate) && !File.Exists(candidate);
}
