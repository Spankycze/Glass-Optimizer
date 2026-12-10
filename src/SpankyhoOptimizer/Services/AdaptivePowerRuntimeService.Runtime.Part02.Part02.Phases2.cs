using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private static bool TryReadAcSettingPhase(string guid, string setting, out int value)
    {
        value = 0;
        if (Guid.TryParse(guid, out Guid schemeGuid) &&
            Guid.TryParse(CpuSubgroup, out Guid subgroupGuid) &&
            Guid.TryParse(setting, out Guid settingGuid) &&
            RustNativeCore.TryReadAcPowerValueIndex(schemeGuid, subgroupGuid, settingGuid, out uint nativeValue) &&
            nativeValue <= int.MaxValue)
        {
            value = (int)nativeValue;
            Interlocked.Exchange(ref _acSettingFaultReported, 0);
            return true;
        }

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{guid}\{CpuSubgroup}\{setting}");
            object? raw = key?.GetValue("ACSettingIndex");
            // Registrová odpověď dorazila, tedy i absence je čistý výsledek:
            // značka se musí smazat, aby příští skutečné selhání bylo slyšet.
            Interlocked.Exchange(ref _acSettingFaultReported, 0);
            if (raw == null) return false;
            int read = Convert.ToInt32(raw);
            // Stejná horní hranice jako u nativní větve: ten samý uložený DWORD
            // se v registru jeví jako -1 a powercfg by -1 při obnově odmítl.
            if (read < 0) return false;
            value = read;
            return true;
        }
        catch (Exception ex)
        {
            // Výjimka není totéž jako „přepětí v plánu nemá": volající dostane
            // stejnou odpověď, ale bez této značky zůstane nečitelný registr
            // vysvětlen jako „tuhle páku nikdo neřídí". Hraniční značka,
            // protože se čtení opakuje každý tick.
            if (Interlocked.Exchange(ref _acSettingFaultReported, 1) == 0)
                LogService.Error("power", "AI_POWER_AC_SETTING_UNREADABLE " + ex.Message, ex);
            return false;
        }
    }
}

