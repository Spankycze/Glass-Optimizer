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
	private static string HashPath(string path)
	{
		if (!File.Exists(path) && !Directory.Exists(path))
		{
			return "<missing>";
		}
		using SHA256 sHA = SHA256.Create();
		if (File.Exists(path))
		{
			return Convert.ToHexString(sHA.ComputeHash(File.ReadAllBytes(path)));
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (string item in Directory.GetFiles(path, "*", SearchOption.AllDirectories).OrderBy<string, string>((string x) => x, StringComparer.OrdinalIgnoreCase))
		{
			stringBuilder.Append(item.Substring(path.Length)).Append('|');
			stringBuilder.Append(Convert.ToHexString(sHA.ComputeHash(File.ReadAllBytes(item)))).Append('\n');
		}
		return Convert.ToHexString(sHA.ComputeHash(Encoding.UTF8.GetBytes(stringBuilder.ToString())));
	}

	internal static bool MatchesEmbeddedPayloadSha256(Stream embedded, string? expectedSha256)
	{
		if (embedded is null || !embedded.CanRead || expectedSha256 is null ||
			expectedSha256.Length != 64) return false;
		try
		{
			byte[] expected = Convert.FromHexString(expectedSha256);
			byte[] actual = SHA256.HashData(embedded);
			return CryptographicOperations.FixedTimeEquals(actual, expected);
		}
		catch (FormatException) { return false; }
	}

	internal static Stream OpenResource(string name)
	{
		return Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException("Instalační data nebyla nalezena: " + name);
	}

	internal static FrameworkElement LoadUi()
	{
		using Stream input = OpenResource("installer-ui.xaml");
		var settings = new XmlReaderSettings
		{
			IgnoreComments = true,
			IgnoreWhitespace = true,
			DtdProcessing = DtdProcessing.Prohibit,
			CloseInput = false
		};
		using XmlReader reader = XmlReader.Create(input, settings);
		return (FrameworkElement)XamlReader.Load(reader);
	}

	internal static bool HasRequiredDotNet(out string? version) =>
		InstallerPrerequisites.HasRequiredDotNetRuntime(out version);

	// Displayed in the dependency card and the live log; derived from the single
	// required major so the wording cannot outlive a framework bump.
	internal static string RequiredRuntimeLabel =>
		".NET Runtime " + InstallerPrerequisites.RequiredRuntimeMajor;

	// A corrupted server response must never consume unlimited disk space.
	internal const long MaxDependencyDownloadBytes = 250L * 1024 * 1024;
	internal static void ValidateDownloadBounds(long bytes, long? declaredLength)
	{
		if (bytes < 0 || bytes > MaxDependencyDownloadBytes ||
			(declaredLength.HasValue && (declaredLength.Value < 0 || declaredLength.Value > MaxDependencyDownloadBytes || bytes > declaredLength.Value)))
			throw new InvalidDataException("Stažená komponenta překročila bezpečný limit velikosti.");
	}

	internal static void RequireHttpsDownload(Uri? uri)
	{
		if (uri is null || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(uri.Host) ||
			!string.IsNullOrEmpty(uri.UserInfo))
			throw new InvalidDataException("Zdroj komponenty musí používat důvěryhodné HTTPS.");
	}

	internal static async Task DownloadAsync(string url, string destination, Action<int>? progress)
	{
		RequireHttpsDownload(new Uri(url, UriKind.Absolute));
		using HttpClient client = new HttpClient
		{
			Timeout = TimeSpan.FromMinutes(10L)
		};
		client.DefaultRequestHeaders.UserAgent.ParseAdd("SpankyhoOptimizerSetup/" + Version);
		using HttpResponseMessage response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
		response.EnsureSuccessStatusCode();
		RequireHttpsDownload(response.RequestMessage?.RequestUri);
		long? total = response.Content.Headers.ContentLength;
		ValidateDownloadBounds(0, total);
		await using Stream input = await response.Content.ReadAsStreamAsync();
		await using FileStream output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true);
		byte[] buffer = new byte[131072];
		long written = 0L;
		while (true)
		{
			int num;
			int read = (num = await input.ReadAsync(buffer, 0, buffer.Length));
			if (num <= 0)
			{
				break;
			}
			ValidateDownloadBounds(checked(written + read), total);
			await output.WriteAsync(buffer, 0, read);
			written += read;
			if (total.HasValue && total.Value > 0)
			{
				progress?.Invoke((int)Math.Min(100L, written * 100 / total.Value));
			}
		}
		if (total.HasValue && written != total.Value)
			throw new InvalidDataException("Stažená komponenta je neúplná.");
		progress?.Invoke(100);
	}

	// A Microsoft-signed Evergreen WebView2 bootstrapper can change over time;
	// unlike the pinned .NET Desktop installer we must verify its Authenticode
	// chain and expected publisher before executing downloaded bytes.
	internal static async Task VerifyMicrosoftSignatureAsync(string file)
	{
		string safePath = file.Replace("'", "''", StringComparison.Ordinal);
		string script = "$s=Get-AuthenticodeSignature -LiteralPath '" + safePath +
			"';if($s.Status -eq 'Valid' -and $s.SignerCertificate -and " +
			"$s.SignerCertificate.Subject -match '(^|, )O=Microsoft Corporation(,|$)')" +
			"{Write-Output 'MICROSOFT_SIGNATURE_OK';exit 0};exit 64";
		string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
		string powershellExe = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.System),
			"WindowsPowerShell", "v1.0", "powershell.exe");
		using Process process = Process.Start(new ProcessStartInfo(powershellExe,
			"-NoProfile -NonInteractive -EncodedCommand " + encoded)
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		}) ?? throw new InvalidOperationException("Ověření digitálního podpisu nelze spustit.");
		Task<string> stdout = process.StandardOutput.ReadToEndAsync();
		Task<string> stderr = process.StandardError.ReadToEndAsync();
		using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(40));
		try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
		catch (OperationCanceledException) when (timeout.IsCancellationRequested)
		{
			try { process.Kill(entireProcessTree: true); } catch { }
			throw new TimeoutException("Ověření podpisu Microsoftu trvalo příliš dlouho.");
		}
		if (process.ExitCode != 0 ||
			!(await stdout.ConfigureAwait(false)).Contains("MICROSOFT_SIGNATURE_OK", StringComparison.Ordinal))
			throw new InvalidDataException("Stažený instalátor WebView2 nemá platný podpis Microsoft Corporation: " +
				(await stderr.ConfigureAwait(false)));
	}


	internal static async Task<int> RunPackageAsync(string file, string arguments)
	{
		using Process? process = Process.Start(new ProcessStartInfo(file, arguments)
		{
			UseShellExecute = false,
			CreateNoWindow = true
		});
		if (process == null)
			throw new InvalidOperationException("Instal?tor z?vislosti se nepoda?ilo spustit.");

		using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
		try
		{
			await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (timeout.IsCancellationRequested)
		{
			try { process.Kill(entireProcessTree: true); } catch { }
			throw new TimeoutException("Instalace z?vislosti p?ekro?ila ?asov? limit.");
		}

		if (!IsSuccessfulInstallerExitCode(process.ExitCode))
			throw new InvalidOperationException("Instalace závislosti selhala (kód " + process.ExitCode + ").");
		return process.ExitCode;
	}


}
