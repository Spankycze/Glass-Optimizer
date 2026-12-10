using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static string RunAiActionsSnapshotSmoke()
    {
        var (fixture, history) = AiActionsSnapshotSmokePhaseA();
        AiActionsSnapshotSmokePhaseB();
        AiActionsSnapshotSmokePhaseC(history);
        AiActionsSnapshotSmokePhaseD(history);
        AiActionsSnapshotSmokePhaseE(history);
        return AiActionsSnapshotSmokePhaseF(fixture, history);
    }


}
