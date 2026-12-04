using SpankyhoOptimizer.Services;

// Náběhová rampa (prah zvýšení, délka kontrolního kroku, doba držení taktu) je
// jediný mechanismus, který drží takt přes krátké mezery v zátěži. Tabulku má
// stejnou na rustové i managed straně; tento test drží obě shodné.
public sealed class AdaptivePowerRampTargetsTests
{
    [Fact]
    public void Ramp_target_table_matches_the_host_mapping()
    {
        Assert.StartsWith(
            "ADAPTIVE_RAMP_TARGETS_SMOKE_OK",
            AdaptivePowerRuntimeService.RunAdaptiveRampTargetsSmoke(),
            StringComparison.Ordinal);
    }
}
