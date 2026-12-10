using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class CatalogService
{

    private static List<TweakDefinition> DriverTweaksPhase()
    {
        return new (string, string, string, TweakRisk)[]
        {
            ("Beep", "System Beep (beep.sys)", "Legacy PC speaker driver.", TweakRisk.Safe),
            ("flpydisk", "Floppy disk driver", "Legacy disketová mechanika.", TweakRisk.Safe),
            ("sfloppy", "SCSI Floppy driver", "Legacy SCSI floppy podpora.", TweakRisk.Safe),
            ("Parport", "Parallel Port driver", "Legacy LPT port.", TweakRisk.Optional),
            ("Parvdm", "Parallel VDM driver", "Legacy parallel VDM.", TweakRisk.Optional),
            ("Serial", "Serial / COM port driver", "Jen pokud COM port nepoužíváš.", TweakRisk.Advanced),
            ("Serenum", "Serial Enumerator driver", "Jen bez sériových zařízení.", TweakRisk.Advanced),
            ("BTHUSB", "Bluetooth USB kernel driver", "Jen pokud Bluetooth nepoužíváš.", TweakRisk.Advanced),
            ("BthEnum", "Bluetooth Enumerator driver", "Jen pokud Bluetooth nepoužíváš.", TweakRisk.Advanced),
            ("cdrom", "CD/DVD-ROM driver", "Může rozbít optickou mechaniku i ISO mount.", TweakRisk.Advanced),
            ("RasAcd", "Remote Access Auto Connection", "Může být potřeba pro VPN.", TweakRisk.Advanced),
            ("iScsiPrt", "Microsoft iSCSI transport", "Nevypínej při použití síťového storage.", TweakRisk.Advanced),
            ("lltdio", "Link-Layer Topology Discovery I/O", "Windows Network Map a discovery.", TweakRisk.Optional),
            ("rspndr", "Link-Layer Topology Responder", "LAN discovery.", TweakRisk.Optional),
            ("NetBT", "NetBIOS over TCP/IP", "Může ovlivnit starší SMB zařízení.", TweakRisk.Advanced),
            ("BthLEEnum", "Bluetooth LE Enumerator", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("BthHFEnum", "Bluetooth Hands-Free Enumerator", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("BthPan", "Bluetooth PAN driver", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("RFCOMM", "Bluetooth RFCOMM driver", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("HidBth", "Bluetooth HID Bus", "Ovlivní BT myši, klávesnice a gamepady.", TweakRisk.Advanced),
            ("BthA2dp", "Bluetooth A2DP", "Ovlivní Bluetooth audio.", TweakRisk.Advanced),
            ("Modem", "Modem driver", "Legacy modem/dial-up.", TweakRisk.Optional),
            ("NdisWan", "NDIS WAN driver", "Může být potřeba pro VPN/PPP.", TweakRisk.Advanced),
            ("wanarp", "Remote Access IP ARP", "Může být potřeba pro VPN.", TweakRisk.Advanced),
            ("vwififlt", "Virtual Wi-Fi Filter", "Potřebné pro hotspot a Miracast.", TweakRisk.Advanced)
        }.Where(x => WindowsComponentCatalogPolicy.DriverRegistered(x.Item1))
         .Select(((string, string, string, TweakRisk) x) => DriverStartTweak(x.Item1, x.Item2, x.Item3, x.Item1 == "Beep", x.Item4)).ToList();
    }
}

