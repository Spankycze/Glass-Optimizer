using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Radios;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakBluetoothService
{
    private sealed record BluetoothPersistentState(bool Enabled);
    private const string PersistentKey = "bluetooth-radio-state-v1";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object CacheLock = new();
    private static readonly TimeSpan RadioCacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan UiStateTtl = TimeSpan.FromMinutes(10);
    private static Radio? _cachedRadio;
    private static DateTime _cachedRadioAt;
    private static Task<Radio?>? _radioFlight;
    private static bool? _cachedState;
    private static DateTime _cachedStateAt;
    private static Task? _uiRefreshTask;
    private static int _generation;

    public static async Task<bool> IsEnabledAsync(CancellationToken token = default)
    {
        Radio? radio = await GetBluetoothAsync(token).ConfigureAwait(false);
        if (radio == null)
        {
            // A deliberately PnP-disabled Bluetooth adapter disappears
            // from Windows.Devices.Radios, but is correctly reported OFF,
            // not missing/broken. This requires native Win32_PnPEntity
            // Code22 for every physical Bluetooth adapter; any missing,
            // inaccessible or other state remains Unsupported.
            var physical = BluetoothAdapterHealthService.Read();
            if (!physical.Available || physical.Adapters.Count == 0 ||
                physical.Adapters.Any(x => x.ErrorCode != 22))
                throw new PlatformNotSupportedException(
                    "Bluetooth radio nebylo nalezeno nebo aplikace nemá přístup.");
            lock (CacheLock)
            {
                _cachedState = false;
                _cachedStateAt = DateTime.UtcNow;
            }
            PersistentHardwareCacheService.WriteMachineStable(
                PersistentKey, new BluetoothPersistentState(false));
            return false;
        }
        bool enabled = radio.State == RadioState.On;
        lock (CacheLock)
        {
            _cachedState = enabled;
            _cachedStateAt = DateTime.UtcNow;
        }
        PersistentHardwareCacheService.WriteMachineStable(PersistentKey, new BluetoothPersistentState(enabled));
        return enabled;
    }

    public static async Task<bool> IsEnabledForUiAsync(CancellationToken token = default)
    {
        lock (CacheLock)
        {
            if (_cachedState.HasValue && DateTime.UtcNow - _cachedStateAt < UiStateTtl)
            {
                QueueUiRefreshLocked();
                return _cachedState.Value;
            }
        }

        if (PersistentHardwareCacheService.TryReadMachineStable<BluetoothPersistentState>(
                PersistentKey, UiStateTtl, out var persisted) &&
            persisted != null)
        {
            lock (CacheLock)
            {
                _cachedState = persisted.Enabled;
                _cachedStateAt = DateTime.UtcNow;
                QueueUiRefreshLocked();
            }
            LogService.Info("performance", $"BLUETOOTH_UI_PERSISTENT_HIT enabled={persisted.Enabled}");
            return persisted.Enabled;
        }

        return await IsEnabledAsync(token).ConfigureAwait(false);
    }

    public static async Task SetEnabledAsync(bool enabled, CancellationToken token = default)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Radio? radio = await GetBluetoothAsync(token).ConfigureAwait(false);
            if (radio == null) throw new PlatformNotSupportedException("Bluetooth radio nebylo nalezeno nebo aplikace nemá přístup.");
            RadioState desired = enabled ? RadioState.On : RadioState.Off;
            if (radio.State != desired)
                await radio.SetStateAsync(desired).AsTask(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (radio.State != desired)
                throw new InvalidOperationException("Bluetooth read-back nepotvrdil nový stav.");

            lock (CacheLock)
            {
                _generation++;
                _cachedState = enabled;
                _cachedStateAt = DateTime.UtcNow;
                _uiRefreshTask = null;
            }
            PersistentHardwareCacheService.WriteMachineStable(PersistentKey, new BluetoothPersistentState(enabled));
        }
        finally { Gate.Release(); }
    }

    private static void QueueUiRefreshLocked()
    {
        if (_uiRefreshTask is { IsCompleted: false }) return;
        int generation = _generation;
        QueueUiRefreshLockedPhase(generation);
    }

    private static async Task<Radio?> GetBluetoothAsync(CancellationToken token)
    {
        Task<Radio?> flight;
        lock (CacheLock)
        {
            if (_cachedRadio != null && DateTime.UtcNow - _cachedRadioAt < RadioCacheTtl)
                return _cachedRadio;

            _radioFlight ??= LoadBluetoothAsync();
            flight = _radioFlight;
        }

        return await GetBluetoothAsyncPhase(token, flight);
    }

    private static async Task<Radio?> LoadBluetoothAsync()
    {
        RadioAccessStatus access = await Radio.RequestAccessAsync().AsTask().ConfigureAwait(false);
        if (access != RadioAccessStatus.Allowed) return null;
        var radios = await Radio.GetRadiosAsync().AsTask().ConfigureAwait(false);
        return radios.FirstOrDefault(x => x.Kind == RadioKind.Bluetooth);
    }
}