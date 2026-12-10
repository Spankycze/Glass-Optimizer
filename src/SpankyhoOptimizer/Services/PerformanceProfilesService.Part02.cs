using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{
    // The guard is the commit point of a performance profile. Never
    // remove an older plan before the new one is protected. All actual
    // Windows operations are passed in, enabling pure synthetic tests.
    internal static async Task<int> EnsureGuardThenCleanupPerformanceDuplicatesAsync(
        string appliedGuid,
        IReadOnlyCollection<string> knownPerformanceGuids,
        Func<string, CancellationToken, Task> ensureGuard,
        Func<CancellationToken, Task<(bool Success, string Output)>> readActive,
        Func<DuplicatePowerPlanCleanupPlan, string, bool> tryRevalidateNative,
        Func<string, CancellationToken, Task<bool>> removeDuplicate,
        Action<string> reportFailure,
        Action onGuardCommitted,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(knownPerformanceGuids);
        ArgumentNullException.ThrowIfNull(ensureGuard);
        ArgumentNullException.ThrowIfNull(readActive);
        ArgumentNullException.ThrowIfNull(tryRevalidateNative);
        ArgumentNullException.ThrowIfNull(removeDuplicate);
        ArgumentNullException.ThrowIfNull(reportFailure);
        ArgumentNullException.ThrowIfNull(onGuardCommitted);
        token.ThrowIfCancellationRequested();
        if (!Guid.TryParse(appliedGuid, out Guid selected) || selected == Guid.Empty)
            throw new InvalidOperationException(
                "Výkonový plán nemá platné GUID; Power Plan guard nebyl registrován.");

        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string candidateText in knownPerformanceGuids)
        {
            if (!Guid.TryParse(candidateText, out Guid candidate) ||
                candidate == Guid.Empty)
                throw new InvalidOperationException(
                    "Seznam starých plánů obsahuje neplatný GUID; úklid byl zablokován.");
            if (candidate != selected) stale.Add(candidate.ToString("D"));
        }
        string normalized = selected.ToString("D");
        var cleanupPlan = new DuplicatePowerPlanCleanupPlan(
            normalized, normalized, stale.ToArray());

        // Failure here is fatal and MUST prevent ANY duplicate deletion.
        await ensureGuard(normalized, token).ConfigureAwait(false);
        // Called directly after successfully verified registration. The
        // caller must not rollback or delete the registered target now.
        onGuardCommitted();

        int removed = 0;
        foreach (string candidate in cleanupPlan.DeleteGuids)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // The core asks the power manager which scheme is active, so the
                // safety revalidation costs no process. The injected tool answer
                // stays for a core without the export.
                if (!tryRevalidateNative(cleanupPlan, candidate))
                {
                    (bool success, string output) = await readActive(token)
                        .ConfigureAwait(false);
                    EnsureDuplicatePowerPlanDeletionStillSafe(
                        cleanupPlan, candidate, success, output);
                }
                token.ThrowIfCancellationRequested();
                if (await removeDuplicate(candidate, token).ConfigureAwait(false))
                    removed++;
                else
                    reportFailure("Úklid duplicit neodstranil plán " + candidate);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw; // caller knows guard is already committed; no rollback
            }
            catch (Exception ex)
            {
                // Best effort AFTER persistence. A failed/changed active
                // read must stop all further deletes; it must not rollback
                // a successfully installed guard or active performance plan.
                reportFailure("Úklid duplicit byl bezpečně přerušen: " + ex.Message);
                break;
            }
        }
        return removed;
    }

    internal sealed record PerformanceApplyPreflight(
        string ActiveGuid, string[] ReusableGuids);


    private const string PerformancePlanName = "Spankyho Performance";

    private const string PowerPlanGuidPattern =
        "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";


    private static string FormatLinkSpeed(long bitsPerSecond) => bitsPerSecond >= 1_000_000_000
        ? $"{bitsPerSecond / 1_000_000_000d:0.##} Gbps"
        : $"{bitsPerSecond / 1_000_000d:0.##} Mbps";


    private static Task<string> ExecuteNicMutationAsync(Func<CancellationToken, string> mutation,
        CancellationToken token) => Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            try { return mutation(token); }
            finally { InvalidateNicCache(); }
        });


    // Only the owner uses these methods: reacquiring nic-mutation here would
    // deadlock. Keep the lease until final read-back AND any recovery complete.
    internal sealed class NicWorkflowLease(IDisposable gate) : IDisposable
    {
        private IDisposable? _gate = gate;

        internal Task<string> SetToggleAsync(string[] names, bool enabled, string adapterName,
            CancellationToken token = default)
            => RunAsync(ct => NativeNicTuningService.SetPropertyEnabled(names, enabled,
                adapterName ?? string.Empty, ct), token);

        internal Task<string> SetValueAsync(string[] names, string value, string adapterName,
            CancellationToken token = default)
            => RunAsync(ct => NativeNicTuningService.SetProperty(names, value,
                adapterName ?? string.Empty, ct), token);

        private async Task<string> RunAsync(Func<CancellationToken, string> mutation, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(_gate == null, this);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(85));
            try { return await ExecuteNicMutationAsync(mutation, deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException("Operace nic-mutation překročila limit 85s.");
            }
        }

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Dispose();
    }


}
