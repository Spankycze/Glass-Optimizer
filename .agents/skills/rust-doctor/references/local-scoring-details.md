## The ceiling decides what to fix first

Every rule carries a tier, and the worst tier present caps the score however
clean the rest is:

| Worst tier present | Its dimension caps at | The whole score caps at |
| --- | --- | --- |
| P0 | 20 | 40 |
| P1 | 50 | 65 |
| P2 | 75 | uncapped |
| P3 | uncapped | uncapped |

One P0 finding makes a hundred P3 repairs worth nothing. Read `audit.score.worst_tier`
and `audit.score.applied_ceiling` first, and repair what sets the ceiling;
`audit.score.ceilings[]`, new in report schema 24, names the rules holding
each one. A withheld rule caps nothing. A lone direct duplicate major scores
72, under the P2 ceiling, and one that only dependencies require publishes at
`info` and weighs nothing.

Under the ceiling the score is a density, not a tally. The model is `core-v6`,
published as `audit.score.model`, and each dimension scores
`round(100 * exp(-D / lambda))`. D counts one distinct site per diagnostic, an
error weighing two, a warning one and an info nothing, each site weighed by the
tier of its rule, P3 one and every tier above doubling the one below, and each
rule discounted by the false-positive rate the pinned corpus measured for it,
over the size of what was scanned: Clippy, the source detectors and the
structural pass divide by the workspace's production kilolines, floored at
two, so the same finding costs a small crate more than a large one, while the
manifest and repository rules divide by nothing, since a workspace has one
`Cargo.toml` whatever its size, except that what a member's own manifest
holds is averaged over the members. Lambda is the density at which a dimension
falls to 37: 3 on maintainability, 4 on security and performance, 6 on
dependencies and 10 on reliability, the most forgiving. The five
dimensions combine at weights 4 for security, 3 for reliability and 2 each for
maintainability, performance and dependencies, and the result lands in one of
three bands: 75 and above reads
`Great`, 50 to 74 `Needs work`, below 50 `Critical`. A clone family is one site
whatever its `related` array names, and findings outside production code stay
visible and cost nothing. Clippy lints the library and binary targets only,
while the native rules also read `tests/`, which is the scope the terminal
report states on its `Scored` line.

The report names the shortlist itself. `audit.score.projected_rule_ids` is the
three rules worth repairing first, in the order to repair them: each is the
rule that gives the most points back on top of the ones before it, through the
ceilings, discounted by its measured rate, so the rule holding a ceiling comes
first. `audit.score.projected_after_top_three` is the score they are worth.
`audit.score.withheld_rule_ids` is what the corpus found wrong more often than
right. Take that ranking as given rather than rebuilding one from the
categories.

