using System;
using System.Runtime.CompilerServices;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{

    private static string BuildPredictionPhase(int fanBias, double anomaly, double confidence, string gamePhase, System.Runtime.CompilerServices.DefaultInterpolatedStringHandler text)
    {
        if (fanBias > 0)
        {
            text.AppendLiteral("předstih +");
            text.AppendFormatted(fanBias);
            text.AppendLiteral(" RPM");
        }
        else if (fanBias < 0)
        {
            text.AppendLiteral("zklidnění ");
            text.AppendFormatted(fanBias);
            text.AppendLiteral(" RPM");
        }
        else
        {
            text.AppendLiteral("bez korekce RPM");
        }

        text.AppendLiteral(" • anomaly ");
        text.AppendFormatted(anomaly, "0");
        text.AppendLiteral(" • confidence ");
        text.AppendFormatted(confidence, "0");
        text.AppendLiteral("%");
        if (gamePhase != "None")
        {
            text.AppendLiteral(" • ");
            text.AppendLiteral(gamePhase);
        }

        return text.ToStringAndClear();
    }
}
