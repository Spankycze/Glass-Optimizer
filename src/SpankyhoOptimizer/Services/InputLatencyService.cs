using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record InputLatencySnapshot(
    bool MouseAccelerationEnabled,
    string MouseSpeed,
    string MouseThreshold1,
    string MouseThreshold2,
    string KeyboardSpeed,
    string KeyboardDelay,
    bool HasMouseRollback);

public static class InputLatencyService
{
    private static string BackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer", "State", "mouse-acceleration-backup.json");

    public static Task<InputLatencySnapshot> ReadAsync(CancellationToken token = default) =>
        Task.Run(ReadCore, token);

    private static InputLatencySnapshot ReadCore()
    {
        using var mouse = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse");
        string mouseSpeed = Convert.ToString(mouse?.GetValue("MouseSpeed")) ?? "0";
        string threshold1 = Convert.ToString(mouse?.GetValue("MouseThreshold1")) ?? "0";
        string threshold2 = Convert.ToString(mouse?.GetValue("MouseThreshold2")) ?? "0";

        bool acceleration =
            !mouseSpeed.Equals("0", StringComparison.OrdinalIgnoreCase) ||
            !threshold1.Equals("0", StringComparison.OrdinalIgnoreCase) ||
            !threshold2.Equals("0", StringComparison.OrdinalIgnoreCase);

        using var keyboard = Registry.CurrentUser.OpenSubKey(@"Control Panel\Keyboard");
        string keyboardSpeed = Convert.ToString(keyboard?.GetValue("KeyboardSpeed")) ?? "Nezjištěno";
        string keyboardDelay = Convert.ToString(keyboard?.GetValue("KeyboardDelay")) ?? "Nezjištěno";

        return new InputLatencySnapshot(
            acceleration,
            mouseSpeed,
            threshold1,
            threshold2,
            keyboardSpeed,
            keyboardDelay,
            File.Exists(BackupPath));
    }

}
