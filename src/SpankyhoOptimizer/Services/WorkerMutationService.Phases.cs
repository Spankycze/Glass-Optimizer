using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerMutationService
{

    public static Task<WorkerAck> SetIntelBluetoothDeviceStateAsyncPhase(IntelBluetoothDeviceStateRequest request, string id, SpankyhoOptimizer.Models.DeviceInfo? device)
    {
        bool alreadyInRequestedState = request.Enable ? device.ProblemCode == 0 : device.ProblemCode == 22;
        if (alreadyInRequestedState) return Task.FromResult(new WorkerAck());
        if (!RustNativeCore.TrySetIntelBluetoothDeviceState(id, request.Enable, out int error))
            throw new InvalidOperationException(
                $"Intel Bluetooth: {DescribeDeviceMutationFailure(error)}");

        IReadOnlyList<SpankyhoOptimizer.Models.DeviceInfo>? readback = RustNativeCore.TryGetPresentDevicesByClass("Bluetooth", CancellationToken.None);
        SpankyhoOptimizer.Models.DeviceInfo? actual = readback?.FirstOrDefault(item =>
            item.Class.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) &&
            item.Manufacturer.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.InstanceId, id, StringComparison.OrdinalIgnoreCase));
        int expectedProblem = request.Enable ? 0 : 22;
        if (actual?.ProblemCode != expectedProblem)
        {
            // Compensate only if read-back still identifies this exact target.
            if (actual?.ProblemCode is 0 or 22)
                RustNativeCore.TrySetIntelBluetoothDeviceState(id, enable: !request.Enable, out _);
            throw new InvalidOperationException("Intel Bluetooth PnP read-back failed; compensating restore requested");
        }
        return Task.FromResult(new WorkerAck());
    }
}
