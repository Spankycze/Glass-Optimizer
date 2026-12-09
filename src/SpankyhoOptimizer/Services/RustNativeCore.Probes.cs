using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    public static bool IsAvailable
    {
        get
        {
            if (_available.HasValue) return _available.Value;
            try { _available = spanky_native_version() >= 0x000D0700; }
            catch (DllNotFoundException) { _available = false; }
            catch (EntryPointNotFoundException) { _available = false; }
            catch (BadImageFormatException) { _available = false; }
            return _available.Value;
        }
    }

    // The loaded native module cannot change ABI during this process.
    public static uint Version => IsAvailable ? _version ??= spanky_native_version() : 0;

    // The mutating entry points arrived together in ABI 0x000D2600. An older core
    // simply keeps the tool path it always used, so no call site needs a version
    // test of its own.
    private const uint MutationAbi = 0x000D2600;

    // Arrived alone, after the rest of the mutating set, so it carries its own
    // floor instead of raising MutationAbi and disabling those older calls
    // against the library that shipped with them.
    private const uint TaskEnableAbi = 0x000D2700;

    // The batched runtime read arrived after the enabling write, so it carries its
    // own floor instead of raising TaskEnableAbi above the core that shipped with it.
    private const uint TaskRuntimeAbi = 0x000D2800;

    private const int TaskRuntimeRowBytes = 24;

    // The XML read shipped with the same batch as the runtime rows, so it needs a
    // floor of its own for a core that answers one and not the other.
    private const uint TaskXmlAbi = 0x000D2900;

    private const int MaxTaskXmlBytes = 1024 * 1024;

    private static int _taskXmlHint = 16 * 1024;

    // The batched definition read shipped after the single-name one, so it carries
    // its own floor instead of raising TaskXmlAbi above a core that answers only one.
    private const uint TaskXmlBatchAbi = 0x000D2A00;

    private const int TaskXmlRowHeaderBytes = 8;

    private const int MaxTaskXmlBatchBytes = 16 * 1024 * 1024;

    // Not a scheduler HRESULT: the native reader marks a name it will not judge.
    private const int TaskXmlRowNoVerdict = 0x4000_0001;

    private static int _taskXmlBatchHint = 64 * 1024;

    // The checked enable batch is the first native call that both writes a task
    // state and reverses one it applied, so it carries its own floor.
    private const uint TaskEnableBatchAbi = 0x000D2C00;

    private const int TaskEnableRowBytes = 12;

    /// Reads a native UTF-8 snapshot in a single pass. A zero-capacity query
    /// builds the whole snapshot and throws it away, so the size remembered from
    /// an earlier read is offered first; only a too-small guess costs a rerun.
    private static bool TryReadUtf8Snapshot(
        Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        nint capacity = hintBytes;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (capacity <= 0 || capacity > maxBytes) return false;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                // A negative answer is always the exact size required, never a
                // partial copy, so a too-small guess can be retried once.
                nint written = read(buffer, (nuint)capacity);
                // `-1` is the exports' own "no verdict" code; `0` is a valid
                // empty payload and must not be mistaken for a failed read.
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxBytes) return false;
                    // Only ever grow the guess: shrinking it would make a second
                    // consumer of the same export pay for another rerun.
                    if (needed > hintBytes) hintBytes = (int)needed;
                    capacity = (nint)needed;
                    continue;
                }
                if (written < 0) return false;
                payload = new byte[(int)written];
                if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return false;
    }

    // Initial buffer guesses for the snapshot reads above; a read that outgrows
    // its guess remembers the exact size instead of probing for it.
    private static int _powerSchemeSnapshotHint = 4 * 1024;

    private static int _serviceStatusSnapshotHint = 64 * 1024;

    private static int _serviceStatusQueryHint = 1024;

    private static int _shellHandlerRowsHint = 4 * 1024;

    private static int _contextMenuHandlersHint = 4 * 1024;

    private static int _powerShellModuleVersionsHint = 1024;

    private static int _autoServiceRowsHint = 4 * 1024;

    private static int _driverStatusSnapshotHint = 32 * 1024;

    private static int _fixedVolumeSnapshotHint = 4 * 1024;

    private static int _fixedVolumeMetadataHint = 4 * 1024;

    private static int _physicalDiskSnapshotHint = 8 * 1024;

    private static int _smbiosMemoryInventoryHint = 4 * 1024;

    private static int _networkAdapterSnapshotHint = 8 * 1024;

    private static int _systemRestoreRecordsHint = 4 * 1024;

    private static int _optionalFeatureStatesHint = 32 * 1024;

    private static int _mtuAdapterSnapshotHint = 16 * 1024;

    private static int _presentDevicesHint = 64 * 1024;

    private static int _usbHidDeviceCandidatesHint = 16 * 1024;

    private static int _disconnectedUsbHidHint = 8 * 1024;

    private static int _eventLogChannelsHint = 64 * 1024;

    private static int _windowsUpdateErrorsHint = 4 * 1024;

    private static int _powerAliasRowsHint = 4 * 1024;

    // The live upstream document carries a few hundred resolvers, so the rows
    // it produces are well past a megabyte only if something is wrong.
    private static int _dnsUpstreamRowsHint = 32 * 1024;

    private static int _disconnectedDevicesHint = 64 * 1024;

    private static int _driverInventoryHint = 128 * 1024;

    private static int _deviceInventoryHint = 8 * 1024;

    private static int _serviceRegistryHint = 4 * 1024;

    private static int _serviceCatalogHint = 64 * 1024;

    private static int _directoryUsageHint = 4 * 1024;

    private const int NtfsCompressionRowBytes = 256;

    private static int _taskInventoryHint = 128 * 1024;

    private static int _registryKeyValuesHint = 16 * 1024;

    private static int _registryValueHint = 4 * 1024;

    private static int _registryValuesHint = 1024;

    private static int _audioEndpointIdsHint = 4 * 1024;

    private static int _installedAppRowsHint = 256 * 1024;

    private static int _installedPackageHint = 4 * 1024;

    private static int _installedAppLogoHint = 4 * 1024;

    private static int _indirectStringHint = 1024;

    private static int _powerLabelHint = 64;

    private static int _interruptPolicyLabelHint = 64;

    private static int _interruptDeviceGroupHint = 64;

    private static int _versionInfoHint = 4 * 1024;

    private static int _pnpCoverageHint = 128 * 1024;

    private static int _inventoryHealthCountsHint = 256;

    private static int _netAdapterCimHint = 4 * 1024;

    private static int _serviceDependentsHint = 4 * 1024;

    // Process snapshots differ per column mode, so each keeps its own size.
    private static int _processSnapshotHint = 64 * 1024;

    private static int _processCpuSnapshotHint = 64 * 1024;

    private static int _processUsageSnapshotHint = 64 * 1024;

    private static int _topWorkingSetSnapshotHint = 64 * 1024;

    private static int _namedProcessAggregateHint = 64 * 1024;

    private static int _namedProcessIdsHint = 64 * 1024;

    // Advanced property rows carry instance paths and option lists, so they are
    // the largest CIM answer; a buffer that already fits keeps the read at one
    // query. Only a genuinely oversized answer pays for the second round.
    private const int CimRowsCapacity = 16 * 1024;

    // Authenticode answers stay authoritative or not: 0 carries the signer
    // display name, -3 and -4 are the OS verdict, and -1/-2/-5 mean the native
    // layer produced nothing so the caller must verify on its own.
    private const nuint AuthenticodeSignerCapacity = 4096;
}
