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

    private static List<TweakDefinition> ServiceTweaksPhase()
    {
        var list = new (string, string, int, bool, string)[]
        {
            ("Fax", "Fax", 4, false, "Fax je na gaming PC obvykle nepotřebný; ruční volba, ne performance Recommended."),
            ("MapsBroker", "Downloaded Maps Manager", 4, false, "Offline mapy; ruční volba, ne performance Recommended."),
            ("RetailDemo", "Retail Demo", 4, false, "Retail demo režim; ruční volba."),
            ("RemoteRegistry", "Remote Registry", 4, false, "Vzdálená editace registru; bezpečnostní/administrativní volba, ne performance Recommended."),
            ("Spooler", "Print Spooler", 3, false, "Manual jen pokud netiskneš."),
            ("bthserv", "Bluetooth Support", 3, false, "Manual jen bez Bluetooth zařízení."),
            ("XblAuthManager", "Xbox Live Auth", 3, false, "Manual pokud nepoužíváš Xbox/Game Pass."),
            ("XblGameSave", "Xbox Live Game Save", 3, false, "Manual pokud nepoužíváš Xbox/Game Pass."),
            ("XboxNetApiSvc", "Xbox Networking", 3, false, "Manual pokud nepoužíváš Xbox/Game Pass."),
            ("WbioSrvc", "Windows Biometric Service", 3, false, "Jen bez biometrického zařízení."),
            ("PhoneSvc", "Phone Service", 3, false, "Jen pokud nepoužíváš Phone Link."),
            ("SCardSvr", "Smart Card", 3, false, "Jen bez čtečky Smart Card."),
            ("ScDeviceEnum", "Smart Card Device Enumeration", 3, false, "Jen bez čtečky Smart Card."),
            ("SCPolicySvc", "Smart Card Removal Policy", 3, false, "Jen bez čtečky Smart Card."),
            ("SensorService", "Sensor Service", 3, false, "Jen bez senzorů."),
            ("SensrSvc", "Sensor Monitoring", 3, false, "Jen bez senzorů."),
            ("SensorDataService", "Sensor Data Service", 3, false, "Jen bez senzorů."),
            ("FrameServer", "Windows Camera Frame Server", 3, false, "Jen bez kamery nebo capture zařízení."),
            ("DiagTrack", "Connected User Experiences / Telemetry", 3, false, "Ruční omezení diagnostické telemetrie."),
            ("WerSvc", "Windows Error Reporting", 3, false, "Manual zachová hlášení chyb podle potřeby."),
            ("SysMain", "SysMain", 3, false, "Na moderním SSD není vypnutí univerzálně rychlejší."),
            ("WSearch", "Windows Search", 3, false, "Manual omezí indexing, ale zpomalí hledání."),
            ("wisvc", "Windows Insider Service", 3, false, "Jen mimo Windows Insider program."),
            ("WMPNetworkSvc", "Windows Media Player Network Sharing", 3, false, "Starší síťové sdílení médií."),
            ("WalletService", "Wallet Service", 3, false, "Na desktopu obvykle nemusí běžet automaticky."),
            ("diagnosticshub.standardcollector.service", "Diagnostics Hub Collector", 3, false, "Collector pro vývoj a troubleshooting."),
            ("AJRouter", "AllJoyn Router", 3, false, "Legacy IoT komunikace."),
            ("SSDPSRV", "SSDP Discovery", 3, false, "UPnP / SSDP discovery; ponech pokud používáš chytrá zařízení nebo DLNA."),
            ("upnphost", "UPnP Device Host", 3, false, "Hostování UPnP zařízení; volitelné na běžném gaming PC."),
            ("Wecsvc", "Windows Event Collector", 3, false, "Vzdálený sběr event logů, typicky firemní/admin scénáře."),
            ("WinRM", "Windows Remote Management", 3, false, "PowerShell Remoting / WinRM; neměň pokud jej používáš."),
            ("icssvc", "Windows Mobile Hotspot", 3, false, "Potřebné pro Mobile Hotspot a některé sdílené síťové scénáře."),
            ("SharedAccess", "Internet Connection Sharing", 3, false, "Potřebné pro ICS/hotspot a některé virtualizační scénáře."),
            ("RemoteAccess", "Routing and Remote Access", 3, false, "Routing/VPN server scénáře."),
            ("RasAuto", "Remote Access Auto Connection Manager", 3, false, "Automatická VPN/dial-up připojení."),
            ("lfsvc", "Geolocation Service", 3, false, "Ovlivní aplikace využívající polohu."),
            ("stisvc", "Windows Image Acquisition", 3, false, "Potřebné pro skenery a některé fotoaparáty."),
            ("TrkWks", "Distributed Link Tracking Client", 3, false, "Sleduje odkazy na soubory přes NTFS/doménu; pouze volitelná změna."),
            ("CscService", "Offline Files", 3, false, "Potřebné pro offline síťové soubory."),
            ("WebClient", "WebClient / WebDAV", 3, false, "Potřebné pro WebDAV."),
            ("fdPHost", "Function Discovery Provider Host", 3, false, "Nech při síťovém sdílení a tiskárnách."),
            ("FDResPub", "Function Discovery Resource Publication", 3, false, "Publikuje PC do lokální sítě."),
            ("lmhosts", "TCP/IP NetBIOS Helper", 3, false, "Pomáhá starším NetBIOS/SMB scénářům."),
            ("NcdAutoSetup", "Network Connected Devices Auto-Setup", 3, false, "Automatické nastavení síťových zařízení."),
            ("WpcMonSvc", "Parental Controls", 3, false, "Neměň při používání rodinných funkcí."),
            ("SEMgrSvc", "Payments and NFC", 3, false, "Secure Element a NFC funkce."),
            ("shpamsvc", "Shared PC Account Manager", 3, false, "Funkce režimu Shared PC."),
            ("PrintNotify", "Printer Extensions and Notifications", 3, false, "Jen pokud nepoužíváš tiskárnu."),
            ("BTAGService", "Bluetooth Audio Gateway", 3, false, "Jen bez Bluetooth."),
            ("BthAvctpSvc", "Bluetooth AVCTP Service", 3, false, "Jen bez Bluetooth."),
            ("TabletInputService", "Touch Keyboard and Handwriting", 3, false, "Jen bez dotyku nebo pera."),
            ("TapiSrv", "Telephony", 3, false, "Legacy telephony API."),
            ("TermService", "Remote Desktop Services", 3, false, "Neměň pokud používáš RDP."),
            ("SessionEnv", "Remote Desktop Configuration", 3, false, "Neměň pokud používáš RDP."),
            ("UmRdpService", "Remote Desktop Port Redirector", 3, false, "Neměň pokud používáš RDP."),
            ("RasMan", "Remote Access Connection Manager", 3, false, "Nech pro VPN klienty."),
            ("PcaSvc", "Program Compatibility Assistant", 3, false, "Pomáhá starším aplikacím a instalátorům."),
            ("dmwappushservice", "Device Management WAP Push", 3, false, "Pomocná MDM/WAP Push služba.")
        }.Where(x => WindowsComponentCatalogPolicy.ServiceRegistered(x.Item1))
         .Select(((string, string, int, bool, string) x) => ServiceStartTweak(x.Item1, x.Item2, x.Item3, x.Item4, x.Item5)).ToList();
        list.AddRange(GTweakPortCatalog.ServiceTweaks());
        return list;
    }
}

