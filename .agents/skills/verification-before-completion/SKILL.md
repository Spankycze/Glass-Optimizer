---
name: verification-before-completion
description: "Verify actual results before claiming completion, a fix, passing checks, commit or PR; evidence before assertions. CZ: ověření dokončení, skutečné výsledky testů."
---

# Verification Before Completion

**Evidence before claims. No completion or success claim without relevant verification after the last relevant change.**

1. Identify the exact claim and the smallest complete check that proves it, including mandatory project/release gates. Never substitute a partial check for a required full gate.
2. Run the check when fresh evidence is missing or invalidated. Reuse an observed result for the same unchanged revision, configuration and scope; do not rerun merely to restate it.
3. Inspect the complete relevant result, exit status, failure count and actual behavior. Keep large logs in a task-owned file; read the decisive lines and investigate failures, not the entire unrelated log.
4. Report only what the evidence proves, in Czech unless requested otherwise. Distinguish PASS, FAIL, SKIP and NOT RUN. If verification is unavailable, state the blocker and unverified scope.

| Claim | Evidence required |
|---|---|
| Tests pass | Named test run, zero failures within stated scope |
| Linter/build pass | Actual respective command and result; one does not prove the other |
| Bug fixed | Original symptom reproduced and no longer occurs |
| Regression test | Red-green verified when feasible in an isolated fixture; never revert user/concurrent changes |
| Agent completed | Independent diff inspection and relevant checks |
| Requirements met | Check each acceptance criterion, including real UI behavior where required |

Apply before completion claims, task handoff, dependent phases and any authorized commit/PR. Do not run redundant builds or tests, trust agent reports, guess results, bypass project safety/release gates or commit/publish without authorization.
