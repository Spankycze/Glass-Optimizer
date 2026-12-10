using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

internal static partial class GithubIntegrationSmoke
{

    private static async Task GithubSmokeImportPhaseAsyncPhase(GithubSmokeState state)
    {
        string root = Path.Combine(Path.GetTempPath(), "SpankyGithubTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"snapshot","config"));
        string source = Path.Combine(root,"snapshot","config","tweaks.json");
        string destination = Path.Combine(root,"active-policy.json");
        const string commit = "07ccd8e2e755a706f31569808b31f5b77acad6a9";
        string Fixture(string extra = "") => "{\"WPFTweaksServices\":{\"InvokeScript\":[\"THIS MUST NEVER EXECUTE\"],\"service\":[" +
            "{\"Name\":\"CscService\",\"StartupType\":\"Disabled\"},{\"Name\":\"DiagTrack\",\"StartupType\":\"Disabled\"}," +
            "{\"Name\":\"MapsBroker\",\"StartupType\":\"Manual\"},{\"Name\":\"StorSvc\",\"StartupType\":\"Manual\"}," +
            "{\"Name\":\"SharedAccess\",\"StartupType\":\"Disabled\"}" + extra + "]}}";
        try
        {
            await GithubSmokeCheck(state, "winutil-data-import-feeds-native-consumer", () =>
            {
                File.WriteAllText(source, Fixture());
                Call("WinUtilServicePolicy", "ImportSnapshot", Path.Combine(root,"snapshot"), commit, destination);
                var values = (ServiceChangeRequest[])Call("WinUtilServicePolicy", "ReadFile", destination)!;
                Require(values.Length == 4 && values.All(x => x.Name != "SharedAccess") && values.Single(x=>x.Name=="CscService").StartType == 4, "Allowed native policy not imported correctly.");
                return Task.CompletedTask;
            }).ConfigureAwait(false);
            await GithubSmokeCheck(state, "invalid-import-keeps-previous-policy", () =>
            {
                File.WriteAllText(source, Fixture()); Call("WinUtilServicePolicy", "ImportSnapshot", Path.Combine(root,"snapshot"), commit, destination);
                string previous = File.ReadAllText(destination); File.WriteAllText(source, "{\"WPFTweaksServices\":{\"service\":[]}}"); bool rejected = false;
                try { Call("WinUtilServicePolicy", "ImportSnapshot", Path.Combine(root,"snapshot"), commit, destination); } catch (InvalidDataException) { rejected = true; }
                Require(rejected && File.ReadAllText(destination) == previous, "Malformed snapshot replaced the known-good policy."); return Task.CompletedTask;
            }).ConfigureAwait(false);
            await GithubSmokeCheck(state, "upstream-multiline-json-remains-inert", () =>
            {
                File.WriteAllText(source, Fixture().Replace("THIS MUST NEVER EXECUTE", "first line\r\nsecond line\n\tlast line"));
                Call("WinUtilServicePolicy", "ImportSnapshot", Path.Combine(root,"snapshot"), commit, destination);
                var data = (ServiceChangeRequest[])Call("WinUtilServicePolicy", "ReadFile", destination)!;
                Require(data.Length == 4, "Literal multiline strings broke the data-only importer.");
                return Task.CompletedTask;
             }).ConfigureAwait(false);
             await GithubSmokeCheck(state, "duplicate-service-data-is-rejected", () =>
            {
                File.WriteAllText(source, Fixture(",{\"Name\":\"CscService\",\"StartupType\":\"Automatic\"}")); bool rejected = false;
                try { Call("WinUtilServicePolicy", "ImportSnapshot", Path.Combine(root,"snapshot"), commit, destination); } catch (InvalidDataException) { rejected = true; }
                Require(rejected, "Conflicting service entries accepted."); return Task.CompletedTask;
            }).ConfigureAwait(false);
        }
        finally { Directory.Delete(root, true); }
    }
}

