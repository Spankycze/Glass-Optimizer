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

// Explicit regression command only. Fixtures never change a real service or run upstream scripts.
internal static partial class GithubIntegrationSmoke
{

    private sealed class GithubSmokeState
    {
        internal List<object> Results { get; } = new();
        internal int Failures { get; set; }
    }

    private static async Task GithubSmokeCheck(GithubSmokeState state, string name, Func<Task> test)
    {
        try { await test().ConfigureAwait(false); state.Results.Add(new { name, outcome = "PASS" }); }
        catch (Exception ex) { state.Failures++; state.Results.Add(new { name, outcome = "FAIL", error = ex.Message }); }
    }

    private static Task GithubSmokePolicy(bool force, bool enabled, bool snapshot, DateTime? checkedUtc, bool expected)
        {
            bool actual = (bool)Call("UpstreamUpdatePolicy", "ShouldProbe", force, enabled, snapshot, checkedUtc, DateTime.UtcNow)!;
            Require(actual == expected, "Incorrect upstream due/opt-out policy."); return Task.CompletedTask;
        }

    private static async Task GithubSmokePhaseAAsync(GithubSmokeState state)
    {
        await GithubSmokeCheck(state, "manual-force-overrides-auto-optout", () => GithubSmokePolicy(true, false, true, DateTime.UtcNow, true)).ConfigureAwait(false);
        await GithubSmokeCheck(state, "auto-optout-remains-respected", () => GithubSmokePolicy(false, false, false, null, false)).ConfigureAwait(false);
        await GithubSmokeCheck(state, "missing-snapshot-not-treated-as-current", () => GithubSmokePolicy(false, true, false, DateTime.UtcNow, true)).ConfigureAwait(false);
        await GithubSmokeCheck(state, "hourly-source-freshness", () => GithubSmokePolicy(false, true, true, DateTime.UtcNow.AddHours(-2), true)).ConfigureAwait(false);
        await GithubSmokeCheck(state, "fresh-source-does-not-poll", () => GithubSmokePolicy(false, true, true, DateTime.UtcNow, false)).ConfigureAwait(false);
        await GithubSmokeCheck(state, "download-does-not-equal-installed-code", () =>
        {
            Require((string)Call("UpstreamUpdatePolicy", "IntegrationMode", "sophia")! == "reference", "Sophia snapshot presented as runtime.");
            Require((string)Call("UpstreamUpdatePolicy", "IntegrationMode", "winhance")! == "native-port", "Native port presented as auto-imported code.");
            Require((string)Call("UpstreamUpdatePolicy", "IntegrationMode", "dnshop")! == "live-catalog", "DNS consumer missing.");
            return Task.CompletedTask;
        }).ConfigureAwait(false);
    }

    private static async Task GithubSmokePhaseBAsync(GithubSmokeState state)
    {
        await GithubSmokeCheck(state, "missing-service-skipped-and-next-applied", async () =>
        {
            int calls = 0;
             var r = await Batch(true, (item, _) => { calls++; if (item.Name == "missing") throw new Win32Exception(1060); return Task.CompletedTask; }).ConfigureAwait(false);
            Require(calls == 2 && Field(r,"Errors").Length == 0 && Field(r,"Skipped").Length == 1, "Missing service aborted or falsely failed the batch.");
        }).ConfigureAwait(false);
        await GithubSmokeCheck(state, "strict-service-batch-still-reports-missing", async () =>
        {
            var r = await Batch(false, (item, _) => item.Name == "missing" ? Task.FromException(new Win32Exception(1060)) : Task.CompletedTask).ConfigureAwait(false);
            Require(Field(r,"Errors").Length == 1 && Field(r,"Skipped").Length == 0, "Strict mutation lost its missing-service error.");
        }).ConfigureAwait(false);
        await GithubSmokeCheck(state, "access-denied-never-treated-as-missing", async () =>
        {
            var r = await Batch(true, (item, _) => item.Name == "missing" ? Task.FromException(new Win32Exception(5)) : Task.CompletedTask).ConfigureAwait(false);
            Require(Field(r,"Errors").Length == 1 && Field(r,"Skipped").Length == 0, "Access denied was swallowed.");
        }).ConfigureAwait(false);
        await GithubSmokeCheck(state, "batch-cancellation-is-propagated", async () =>
        {
            using var cts = new CancellationTokenSource(); int calls = 0; bool cancelled = false;
             try { await Batch(true, (_, _) => { calls++; cts.Cancel(); return Task.FromCanceled(cts.Token); }, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { cancelled = true; }
            Require(cancelled && calls == 1, "Cancellation was converted into a per-service error.");
        }).ConfigureAwait(false);
    }

    private static async Task GithubSmokeImportPhaseAsync(GithubSmokeState state)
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

    private static async Task GithubSmokeCachePhaseAsync(GithubSmokeState state)
    {
        await GithubSmokeCheck(state, "source-cache-writable-without-admin", () =>
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + Path.DirectorySeparatorChar;
            Require(UpstreamSourceUpdateService.Root.StartsWith(local, StringComparison.OrdinalIgnoreCase), "Source cache still requires ProgramData write privileges.");
            Directory.CreateDirectory(UpstreamSourceUpdateService.Root);
            string probe = Path.Combine(UpstreamSourceUpdateService.Root, ".test-" + Guid.NewGuid().ToString("N"));
            try { File.WriteAllText(probe, "probe"); Require(File.ReadAllText(probe)=="probe", "Source cache write/read failed."); }
            finally { if (File.Exists(probe)) File.Delete(probe); }
            return Task.CompletedTask;
            }).ConfigureAwait(false);
        await GithubSmokeCheck(state, "bundled-or-active-policy-is-consumed", () =>
        {
            var data = (ServiceChangeRequest[])Call("WinUtilServicePolicy", "ReadRecommended")!;
            Require(data.Length == 4 && data.All(x => x.Name != "SharedAccess"), "Native consumer is disconnected from the policy data.");
            return Task.CompletedTask;
         }).ConfigureAwait(false);
         await GithubSmokeCheck(state, "missing-copy-not-labelled-newer-commit", () =>
        {
            var status = new UpstreamSourceStatus("winutil", "WinUtil", "ChrisTitusTech/winutil", "07ccd8e2e755a706f31569808b31f5b77acad6a9", DateTime.UtcNow, null, false, null)
                { LatestCommit = "07ccd8e2e755a706f31569808b31f5b77acad6a9" };
            Require(!status.NewerSourceAvailable, "A missing local copy is incorrectly reported as a newer GitHub revision.");
            return Task.CompletedTask;
         }).ConfigureAwait(false);
    }

    private static async Task GithubSmokeWorkerPhaseAsync(GithubSmokeState state)
    {
        await GithubSmokeCheck(state, "native-worker-missing-service-contract", async () =>
        {
            // A random service that is confirmed absent cannot have any configuration changed.
            string name = "Spanky_Test_Absent_" + Guid.NewGuid().ToString("N");
            Require(ServiceSafetyService.ReadStartType(name) == null, "Unexpected fixture collision.");
            var items = new[] { new ServiceChangeRequest(name, 3) };
            var optional = (Task<string[]>)Call("WorkerMutationService", "SetServicesBatchAsync", new ServiceBatchRequest(items, true), CancellationToken.None)!;
             Require((await optional.ConfigureAwait(false)).Length == 0, "Native missing-service error was not skipped by Recommended.");
            var strict = (Task<string[]>)Call("WorkerMutationService", "SetServicesBatchAsync", new ServiceBatchRequest(items), CancellationToken.None)!;
             Require((await strict.ConfigureAwait(false)).Length == 1, "Strict native batch lost a real ERROR_SERVICE_DOES_NOT_EXIST error.");
         }).ConfigureAwait(false);
         await GithubSmokeCheck(state, "clean-install-bundled-policy-without-cache", () =>
        {
            // Read the installed artifact explicitly, even when a user cache happens to exist.
            string file = Path.Combine(AppContext.BaseDirectory, "Assets", "WinUtilServicePolicy.json");
            var data = (ServiceChangeRequest[])Call("WinUtilServicePolicy", "ReadFile", file)!;
            Require(data.Length == 4, "Clean-install fallback is missing or invalid.");
            return Task.CompletedTask;
         }).ConfigureAwait(false);
        await GithubSmokeCheck(state, "packaged-winutil-attribution-present", () =>
        {
            string license = Path.Combine(AppContext.BaseDirectory, "Assets", "Licenses", "WinUtil-MIT.txt");
            Require(File.Exists(license) && File.ReadAllText(license).Contains("CT Tech Group LLC", StringComparison.Ordinal), "WinUtil license not packaged.");
            return Task.CompletedTask;
         }).ConfigureAwait(false);
    }

}

