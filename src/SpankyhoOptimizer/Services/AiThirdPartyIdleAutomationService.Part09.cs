using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    // v16.181: Do not treat the unnamed Run key (Default) value as an
    // autorun entry. Malformed/nonstring/blank named values may be displayed,
    // but native toggles and AI auto-mutation are not permitted.
    // Everything here is an in-memory synthetic fixture.
    internal static bool RunStartupRegistryAdmission181Smoke()
    {
        if (!StartupRegistryAdmissionClassifiedPhase()) return false;
        var (nativePass, good) = StartupRegistryAdmissionNativePhase();
        return nativePass && StartupRegistryAdmissionManagePhase(good);
    }


}
