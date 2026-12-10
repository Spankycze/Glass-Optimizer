using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Radios;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakBluetoothService
{

    private static async Task<Radio?> GetBluetoothAsyncPhase(CancellationToken token, Task<Radio?> flight)
    {
        try
        {
            Radio? radio = await flight.WaitAsync(token).ConfigureAwait(false);
            lock (CacheLock)
            {
                _cachedRadio = radio;
                _cachedRadioAt = DateTime.UtcNow;
                if (ReferenceEquals(_radioFlight, flight))
                    _radioFlight = null;
            }
            return radio;
        }
        catch
        {
            lock (CacheLock)
                if (ReferenceEquals(_radioFlight, flight))
                    _radioFlight = null;
            throw;
        }
    }
}
