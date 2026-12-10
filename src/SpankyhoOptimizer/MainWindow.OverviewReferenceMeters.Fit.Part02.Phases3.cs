using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunReferenceOverviewPolicySmokePhase2()
    {
        if(ReferenceColor(0,191,255).Color.B<200)throw new InvalidOperationException("cyan gauge palette");
        double[] values={0,12,48,100};
        foreach(double value in values){
            int lit=Math.Clamp((int)Math.Round(value*22/100),0,22);
            if(lit<0||lit>22)throw new InvalidOperationException("segment bound");
        }
        var compact = ReferenceFitHeights(636,630,99,42,78);
        var tall = ReferenceFitHeights(736,630,99,42,78);
        var repeated = ReferenceFitHeights(736,730,tall.Plot,tall.Spark,tall.Info);
        var smaller = ReferenceFitHeights(536,730,tall.Plot,tall.Spark,tall.Info);
        if (compact != new ReferenceOverviewHeights(99,42,78) ||
            Math.Abs(tall.Plot-139)>0.01 ||
            Math.Abs(tall.Spark-64)>0.01 ||
            Math.Abs(tall.Info-94)>0.01 ||
            Math.Abs((tall.Plot-99) + 2*(tall.Spark-42) + (tall.Info-78)-100)>0.01 ||
            Math.Abs(repeated.Plot-tall.Plot)>0.01 ||
            Math.Abs(repeated.Spark-tall.Spark)>0.01 ||
            Math.Abs(repeated.Info-tall.Info)>0.01 ||
            smaller != compact)
            throw new InvalidOperationException("Distributed viewport height or resize idempotence regressed.");
        return RunReferenceOverviewPolicySmokePhase();
    }
}
