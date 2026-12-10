using System;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiWorkloadStabilizer
{

    private AiWorkloadClass ManagedUpdatePhase(AiWorkloadClass observed)
    {
        if (_stable == AiWorkloadClass.Unknown)
        {
            _stable = observed;
            _candidate = observed;
            _votes = 0;
            return _stable;
        }

        if (observed == _stable)
        {
            _candidate = observed;
            _votes = 0;
            return _stable;
        }

        int required = observed switch
        {
            AiWorkloadClass.Idle => 3,
            AiWorkloadClass.Background => 2,
            AiWorkloadClass.Interactive => 2,
            _ => 2
        };
        return Vote(observed, required);
    }
}
