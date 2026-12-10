using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;
using ReasonCode = SpankyhoOptimizer.Services.RustNativeCore.RecommendedReason;
using TierCode = SpankyhoOptimizer.Services.RustNativeCore.RecommendedTier;

namespace SpankyhoOptimizer.Services;

public static partial class RecommendedEngine
{

    private static RecommendationDecision EvaluatePhase(TweakDefinition t, HardwareSnapshot hw, TweakVersionStatus? version, RustNativeCore.RecommendedResult result)
    {
        string reason = result.Reason switch
        {
            ReasonCode.NotLoaded => "Tweak není na tomto systému načtený nebo podporovaný.",
            ReasonCode.Unsupported or ReasonCode.VersionMessage => version!.Message,
            ReasonCode.Manual => "Není součástí bezpečného Recommended profilu.",
            ReasonCode.Excluded => "Vyloučeno uživatelem v bezpečném preset editoru.",
            ReasonCode.NoGpu => "Nebyla nalezena podporovaná GPU.",
            ReasonCode.HagsBuild => "HAGS vyžaduje modernější Windows build.",
            ReasonCode.NoStorage => "Nebyl nalezen SSD/NVMe/diskový device pro bezpečný TRIM profil.",
            ReasonCode.NoNetwork => "Nebyl nalezen aktivní síťový adaptér.",
            ReasonCode.LaptopPower => "Na notebooku se změna napájení neaplikuje automaticky.",
            ReasonCode.DetectedPrinter => "Auto-protected: detected printer.",
            ReasonCode.DetectedBluetooth => "Auto-protected: detected Bluetooth hardware.",
            ReasonCode.DetectedCamera => "Auto-protected: detected camera/scanner.",
            ReasonCode.DetectedTouch => "Auto-protected: detected touch/pen device.",
            ReasonCode.DetectedBattery => "Auto-protected: detected battery/mobile platform.",
            ReasonCode.LaptopHeat => "Na notebooku může zvýšit spotřebu a teploty.",
            ReasonCode.BluetoothPresent => "Bluetooth hardware je přítomný.",
            ReasonCode.MemoryCompression => $"Memory Compression je doporučená pro detekovanou RAM: {hw.Overview.Ram}.",
            ReasonCode.Hags => $"HAGS je dostupný pro {hw.Overview.Gpu} na buildu {hw.WindowsBuild}.",
            ReasonCode.Trim => "TRIM je doporučený pro detekované moderní úložiště; read-back se ověří po změně.",
            ReasonCode.Network => "Aktivní síťový adaptér byl detekován; použije se pouze podporovaný read-back stav.",
            ReasonCode.GeneralLaptop => "Bezpečný Recommended kandidát; notebookové napájení je chráněné.",
            ReasonCode.General => "Bezpečný Recommended kandidát pro tento hardware.",
            ReasonCode.UsedPrinter => "Chrání používanou funkci: tisk.",
            ReasonCode.UsedBluetooth => "Chrání používanou funkci: Bluetooth.",
            ReasonCode.UsedXbox => "Chrání používanou funkci: Xbox / Game Pass.",
            ReasonCode.UsedBio => "Chrání používanou funkci: Windows Hello.",
            ReasonCode.UsedPhone => "Chrání používanou funkci: Phone Link.",
            ReasonCode.UsedCamera => "Chrání používanou funkci: kamera/skener.",
            ReasonCode.UsedRdp => "Chrání používanou funkci: Remote Desktop.",
            ReasonCode.UsedVpn => "Chrání používanou funkci: VPN.",
            ReasonCode.UsedTouch => "Chrání používanou funkci: dotyk/pero.",
            ReasonCode.UsedUpdates => "Chrání používanou funkci: aktualizace.",
            ReasonCode.UsedStore => "Chrání používanou funkci: Microsoft Store.",
            ReasonCode.UsedNotifications => "Chrání používanou funkci: oznámení.",
            ReasonCode.UsedHyperv => "Chrání používanou funkci: Hyper-V/WSL2.",
            _ => throw new InvalidOperationException("NativeCore returned an unknown Recommended reason; recommendations blocked.")
        };
        string tier = result.Tier switch
        {
            TierCode.Blocked => "Blocked",
            TierCode.Manual => "Manual",
            TierCode.Custom => "Custom",
            TierCode.Protected => "Protected",
            TierCode.AutoProtected => "AutoProtected",
            TierCode.Safe => "Safe",
            TierCode.Revalidate => "Revalidate",
            _ => throw new InvalidOperationException("NativeCore returned an unknown Recommended tier; recommendations blocked.")
        };
        bool eligible = result.Eligible == 1;
        return new(t.Id, eligible || t.Current, eligible, reason, tier);
    }
}
