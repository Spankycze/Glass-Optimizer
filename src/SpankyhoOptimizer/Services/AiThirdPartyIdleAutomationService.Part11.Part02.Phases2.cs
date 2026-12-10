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

    private void PruneFeedbackPhase(DateTime now)
    {
        if (_feedback.Count <= 128) return;
        foreach (var key in _feedback
            .Where(x => RustNativeCore.TryThirdPartyFeedbackPruneAction(
                x.Value.UpdatedUtc, now,
                _owned.ContainsKey(x.Key), _references.ContainsKey(x.Key),
                out int pruneAction)
                ? pruneAction >= RustNativeCore.ThirdPartyFeedbackPruneEvictPass2
                : now - x.Value.UpdatedUtc > TimeSpan.FromDays(7) &&
                  !_owned.ContainsKey(x.Key) && !_references.ContainsKey(x.Key))
            .OrderBy(x => x.Value.UpdatedUtc)
            .Take(_feedback.Count - 96)
            .Select(x => x.Key).ToArray())
            _feedback.Remove(key);
    }
}
