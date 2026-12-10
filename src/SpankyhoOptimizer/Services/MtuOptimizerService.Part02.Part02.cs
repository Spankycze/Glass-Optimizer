using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class MtuOptimizerService
{
    public static async Task<MtuAdapterInfo> RestoreOriginalAsync(CancellationToken token = default)
    {
        if (!File.Exists(RollbackPath))
            throw new InvalidOperationException("Není uložený původní MTU stav.");

        string json = await File.ReadAllTextAsync(RollbackPath, token).ConfigureAwait(false);
        var snapshot = JsonSerializer.Deserialize<MtuRollbackSnapshot>(json)
            ?? throw new InvalidOperationException("MTU rollback snapshot je neplatný.");

        // A record from the build that stored the display value cannot be trusted as a
        // write target: 1488 is a legal link MTU and a legal interface-row value, so the
        // honest and the stale baseline are indistinguishable by their numbers alone.
        // Refusing is the only outcome that cannot lower a live MTU; the next apply reads
        // the interface row and rewrites the record with the marker, so restore works again.
        if (!snapshot.HasTrustedSource)
            throw new InvalidOperationException(
                "Záznam původního MTU neobsahuje značku zdroje hodnoty, pochází z dřívější verze. Obnovení se z bezpečnostních důvodů neprovede; nové zjištění nejlepšího MTU přečte základ ze stejného API, jaké zapisuje, a záznam přepíše.");

        var current = GetAdapterByName(snapshot.AdapterName)
            ?? throw new InvalidOperationException($"Adaptér '{snapshot.AdapterName}' už není aktivní.");

        try
        {
            if (snapshot.Ipv4Mtu > 0)
            {
                if (TryReadNlMtu(current.Ipv4InterfaceIndex, AfInet, out int nowIpv4) && nowIpv4 == snapshot.Ipv4Mtu)
                    LogService.Info("network", $"MTU_RESTORE_SKIPPED adapter={current.Name} family=ipv4 value={snapshot.Ipv4Mtu} reason=already-original");
                else
                    await SetInterfaceMtuAsync(current.Ipv4InterfaceIndex, AfInet, snapshot.Ipv4Mtu, token).ConfigureAwait(false);
            }

            bool restoreIpv6 = snapshot.Ipv6Mtu >= 1280;
            if (restoreIpv6)
            {
                if (TryReadNlMtu(current.Ipv6InterfaceIndex, AfInet6, out int nowIpv6) && nowIpv6 == snapshot.Ipv6Mtu)
                    LogService.Info("network", $"MTU_RESTORE_SKIPPED adapter={current.Name} family=ipv6 value={snapshot.Ipv6Mtu} reason=already-original");
                else
                    await SetInterfaceMtuAsync(current.Ipv6InterfaceIndex, AfInet6, snapshot.Ipv6Mtu, token).ConfigureAwait(false);
            }

            var after = await ReadBackAsync(current, snapshot.Ipv4Mtu, restoreIpv6 ? snapshot.Ipv6Mtu : null, token).ConfigureAwait(false);
            if (after.Ipv4Mtu != snapshot.Ipv4Mtu || (restoreIpv6 && after.Ipv6Mtu != snapshot.Ipv6Mtu))
                throw new InvalidOperationException("Read-back nepotvrdil obnovený původní MTU stav.");

            LogService.Info("network", $"MTU_RESTORE_OK adapter={after.Name} ipv4={after.Ipv4Mtu} ipv6={after.Ipv6Mtu}");
            return after;
        }
        finally
        {
            // A failed second-family write or a canceled read-back can follow a
            // restore that already landed; ApplyAsync invalidates in its catch,
            // restore must not keep the old recommendation after live changes.
            InvalidateRecommendationCache();
        }
    }

    public static async Task<MtuAdapterInfo> ApplyAsync(
        int mtu,
        bool applyIpv6 = false,
        CancellationToken token = default)
    {
        var (before, baselineIpv4, baselineIpv6, name, dnsBefore, hadConnectivity) = await ApplyMtuSetupPhaseAsync(mtu, applyIpv6, token);
        var flags = new bool[2];
        try
        {
            return await ApplyMtuWriteVerifyPhaseAsync(mtu, applyIpv6, token, before, baselineIpv4, baselineIpv6, name, dnsBefore, hadConnectivity, flags);
        }
        catch (Exception applyError)
        {
            InvalidateRecommendationCache();
            try { await MtuRollbackPhaseAsync(before, baselineIpv4, baselineIpv6, name, flags[0], flags[1]); }
            catch (Exception rollbackError)
            {
                LogService.Error("network", "MTU auto rollback failed", rollbackError);
                throw new AggregateException(
                    "Změna MTU selhala a obnovení původního stavu není potvrzeno. Zkontrolujte aktuální MTU adaptéru.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    public static async Task<string> RunReadbackSmokeAsync(CancellationToken token = default)
    {
        var adapter = await GetActiveAdapterAsync(token).ConfigureAwait(false);
        if (adapter.Ipv4Mtu <= 0) throw new InvalidOperationException("MTU smoke: IPv4 MTU nebylo načteno.");
        return $"MTU_SMOKE_OK adapter={adapter.Name} ipv4={adapter.Ipv4Mtu} ipv6={adapter.Ipv6Mtu}";
    }
}
