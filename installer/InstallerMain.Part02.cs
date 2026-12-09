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
	[STAThread]
	private static int Main(string[] args)
	{
		try
		{
			UpdateFromPid = ParseUpdateFromPid(args);
			if (!TestDestinationIsAllowed(args)) return 32;
			if (TryRunInstallCommand(args) is int installExit) return installExit;
			if (TryRunPayloadSmokeTest(args) is int payloadExit) return payloadExit;
			if (TryRunSelfTest(args) is int selfTestExit) return selfTestExit;
			if (TryRunWindowSmokeTest(args) is int windowExit) return windowExit;
			RunInstallerUi();
			return Environment.ExitCode;
		}
		catch (Exception ex)
		{
			return ReportFatal(ex, args);
		}
	}
}
