using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{

    private static string SetPropertyOnAdapterPhase(string adapterName, string value, CancellationToken token, NicProperty? prop, bool hadConnectivity, bool attempted)
    {
        return RunNicTransaction(() =>
        {
            token.ThrowIfCancellationRequested();
            attempted = true;
            ApplyAdvancedPropertyWithCmdlet(adapterName, prop.DisplayName, value, token);
            RestartAdapterWithCmdlet(adapterName, token);
            WaitForLink(adapterName, token);
            InvalidateAdvancedPropertyCache();
            var verify = ReadAdvancedProperties(adapterName).FirstOrDefault(x =>
                x.RegistryKeyword.Equals(prop.RegistryKeyword, StringComparison.OrdinalIgnoreCase));
            if (verify == null || !verify.DisplayValue.Equals(value, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Read-back nepotvrdil změnu NIC vlastnosti.");
            if (hadConnectivity && !CanReachInternet())
                throw new InvalidOperationException("Po změně NIC vlastnosti se ztratila konektivita.");
            token.ThrowIfCancellationRequested();
            return adapterName + " • " + prop.DisplayName + " = " + verify.DisplayValue;
        }, () =>
        {
            if (!attempted) return;
            var errors = new List<Exception>();
            try { ApplyRegistryValues(prop.Path, prop.RegistryValues); } catch (Exception ex) { errors.Add(ex); }
            try { RestartAdapterWithCmdlet(adapterName); } catch (Exception ex) { errors.Add(ex); }
            try { VerifyRecoveredConnectivity(adapterName, hadConnectivity); } catch (Exception ex) { errors.Add(ex); }
            try { VerifyRegistrySnapshot(adapterName, prop); } catch (Exception ex) { errors.Add(ex); }
            if (errors.Count > 0) throw new AggregateException("NIC property rollback failed.", errors);
        });
    }
}
