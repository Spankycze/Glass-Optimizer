using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    public static AdaptivePowerProfile GetAdaptivePowerProfilePhase(string cpu, string vendor, bool mobile, int logical, string arch, int epp, int coreMin, int incThreshold, int decThreshold, int perfCheck)
    {
        if (mobile)
        {
            epp = 28; coreMin = 10; incThreshold = 25; decThreshold = 15; perfCheck = 20;
        }
        else if (arch is "AMD Ryzen 7000/9000")
        {
            epp = 12; coreMin = 100; incThreshold = 10; decThreshold = 8; perfCheck = 15;
        }
        else if (arch is "AMD Ryzen 3000/5000")
        {
            // Zen 2/3 (např. Ryzen 7 3700X, 2× CCX po 4 jádrech): 50 % coreMin drží
            // celý první CCX odparkovaný bez latence a nechává druhý CCX spát v C6
            // pro vyšší 1T PB2 boost (ve hrách jej rampa odparkuje na 100 %).
            // Vyšší prahy 20/12 % brání zbytečnému Rocket boostu na šum na pozadí.
            epp = 20; coreMin = 50; incThreshold = 20; decThreshold = 12; perfCheck = 15;
        }
        else if (arch == "Intel Hybrid")
        {
            epp = 12; coreMin = 100; incThreshold = 10; decThreshold = 8; perfCheck = 15;
        }
        else if (vendor == "AMD")
        {
            epp = 18; coreMin = 100; incThreshold = 12; decThreshold = 8; perfCheck = 15;
        }
        else if (vendor == "Intel")
        {
            epp = 15; coreMin = 100; incThreshold = 12; decThreshold = 8; perfCheck = 15;
        }
        else
        {
            epp = 20; coreMin = 100; incThreshold = 15; decThreshold = 10; perfCheck = 15;
        }

        return new(cpu, vendor, arch, mobile, logical, epp, 4, coreMin, incThreshold, decThreshold, 2, 1, perfCheck);
    }
}
