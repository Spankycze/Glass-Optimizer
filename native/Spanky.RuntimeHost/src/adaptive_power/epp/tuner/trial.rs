use std::io;

use crate::adaptive_power_types::SavedEppState;
use crate::cancel::CancellationToken;
use crate::time::{qpc_frequency, qpc_now, DotNetDateTime};

use super::super::functions::Functions;
use super::super::samples::{ffi_values, ffi_window, FfiSample, Sample, SampleOutcome};
use super::super::trial::{ExperimentLease, Phase};
use super::super::{
    CANDIDATE_EPP, EVIDENCE_UNAVAILABLE, MAX_INVALID_SAMPLES, REFERENCE_EPP, SAMPLES_PER_WINDOW,
};
use super::report::{describe_opportunity, opportunity_flags};
use super::AdaptivePowerEppTuner;

impl AdaptivePowerEppTuner {
    pub(crate) fn stable_balanced_window(
        &self,
        desired_balanced: bool,
        actual_balanced: bool,
        transition_stamp: i64,
        now_stamp: i64,
        frequency: i64,
    ) -> bool {
        self.functions.is_some_and(|functions| {
            // SAFETY: Čistá monotonic politika nepřebírá ukazatele.
            unsafe {
                (functions.epp_opportunity_timing)(
                    2,
                    transition_stamp,
                    now_stamp,
                    frequency,
                    u8::from(desired_balanced),
                    u8::from(actual_balanced),
                    0,
                    0,
                ) == 1
            }
        })
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají C# TickAsync ABI."
    )]
    pub(crate) fn tick(
        &mut self,
        enabled: bool,
        balanced_mode: bool,
        game_active: bool,
        real_idle: bool,
        cpu_percent: f64,
        temperature_c: Option<f64>,
        plan: Option<&str>,
        active_epp: i32,
        stable_balanced_mode: bool,
        cancellation: &CancellationToken,
    ) -> i32 {
        let Some(functions) = self.functions else {
            self.opportunity = "EPP učení: nativní vyhodnocení není dostupné".to_owned();
            self.end_trial();
            return REFERENCE_EPP;
        };
        self.load_once();
        let current_plan = plan.unwrap_or_default();
        self.current_plan = current_plan.to_owned();
        let now_utc = DotNetDateTime::utc_now().ticks();
        let cooldown_active = self.cooldown_active(functions, now_utc);
        let plan_active = !current_plan.trim().is_empty();
        let flags = opportunity_flags(
            enabled,
            balanced_mode,
            game_active,
            real_idle,
            plan_active,
            stable_balanced_mode,
            cooldown_active,
            self.phase.is_some(),
            temperature_c,
        );
        self.opportunity =
            describe_opportunity(functions.opportunity(flags, cpu_percent, temperature_c));

        if cancellation.is_cancelled() {
            self.preflight_first = None;
            self.abort_trial(functions, "canceled");
            return REFERENCE_EPP;
        }
        if functions.opportunity_gate(flags, cpu_percent, temperature_c) != 1 {
            self.preflight_first = None;
            if self.phase.is_some() {
                // Krátké přepnutí režimu nebo výstel CPU jsou na tomto stroji
                // běžné. Uzavřená brána pokus jen pozastaví: celkový pokus zůstává
                // omezen TrialLimit, takže pozastavený pokus nemůže držet výhradní
                // zámek déle než běžící. Rozestup vzorků, který tím vznikne, posoudí
                // nativní pravidlo srovnatelnosti okna a okno v rámci své rezervy
                // zopakuje.
                return REFERENCE_EPP;
            }
            self.abort_trial(functions, "workload/mode/temperature changed");
            return REFERENCE_EPP;
        }

        let windows_build = self
            .identity
            .as_ref()
            .map_or(0, |identity| identity.windows_build);
        if self.phase.is_none() && self.is_approved(functions, current_plan, now_utc) {
            self.preflight_first = None;
            self.opportunity = "EPP učení: dříve ověřený kandidát EPP 12 je aktivní".to_owned();
            return CANDIDATE_EPP;
        }
        if self.phase.is_none() && cooldown_active {
            self.preflight_first = None;
            return REFERENCE_EPP;
        }
        if self.phase.is_none() && !stable_balanced_mode {
            self.preflight_first = None;
            return REFERENCE_EPP;
        }

        let frequency = match qpc_frequency() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        let monotonic_now = match qpc_now() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };

        if self.phase.is_none() {
            if active_epp != REFERENCE_EPP {
                return REFERENCE_EPP;
            }
            if !functions.preflight_due(self.preflight_retry_at, monotonic_now) {
                self.opportunity = "EPP učení: čeká na opakované stabilní vzorky práce".to_owned();
                return REFERENCE_EPP;
            }
            let preflight = match self.take_sample(cancellation) {
                SampleOutcome::Sample(sample) => sample,
                SampleOutcome::Cancelled => {
                    self.preflight_first = None;
                    return REFERENCE_EPP;
                }
                SampleOutcome::Failed => {
                    self.preflight_first = None;
                    self.preflight_retry_at =
                        functions.preflight_deadline(monotonic_now, frequency, 60);
                    self.opportunity = "EPP učení: pasivní kontrola selhala, odloženo".to_owned();
                    return REFERENCE_EPP;
                }
            };
            let preflight_stamp = match qpc_now() {
                Ok(value) if value > 0 => value,
                _ => {
                    self.preflight_first = None;
                    self.preflight_retry_at =
                        functions.preflight_deadline(monotonic_now, frequency, 60);
                    self.opportunity = "EPP učení: pasivní kontrola selhala, odloženo".to_owned();
                    return REFERENCE_EPP;
                }
            };
            if functions.evidence(4, &preflight.reason) == 1 {
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 5);
                return REFERENCE_EPP;
            }
            if self.sample_blocker(functions, &preflight).unwrap_or(1) != 0 {
                self.preflight_first = None;
                let retry_delay = functions.preflight_retry_delay(&preflight).unwrap_or(60);
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, retry_delay);
                self.opportunity = if retry_delay == 5 {
                    "EPP učení: obnovuje nativní CPU čítače před dalším měřením".to_owned()
                } else {
                    "EPP učení: vzorky práce nejsou porovnatelné, odloženo".to_owned()
                };
                return REFERENCE_EPP;
            }
            let Some(first) = self.preflight_first.as_ref() else {
                self.preflight_first = Some(preflight);
                self.preflight_first_stamp = preflight_stamp;
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 5);
                self.opportunity = "EPP učení: ověřuje stabilnost práce před A/B/A".to_owned();
                return REFERENCE_EPP;
            };
            let first_ffi = FfiSample::new(first);
            let second_ffi = FfiSample::new(&preflight);
            let comparable = functions.preflight_gap_valid(
                self.preflight_first_stamp,
                preflight_stamp,
                frequency,
            ) && functions
                .comparable_preflight(&first_ffi.value, &second_ffi.value)
                .unwrap_or(false);
            if !comparable {
                self.preflight_first = None;
                self.preflight_retry_at =
                    functions.preflight_deadline(preflight_stamp, frequency, 60);
                self.opportunity = "EPP učení: změna práce nebo kolísání, odloženo".to_owned();
                return REFERENCE_EPP;
            }
            self.preflight_first = None;
            let lease = match ExperimentLease::acquire() {
                Ok(value) => value,
                Err(_) => return REFERENCE_EPP,
            };
            self.lease = Some(lease);
            self.phase = Some(Phase::A1);
            self.plan = current_plan.to_owned();
            // Musíme použít čas načtený výše ve stejném ticku. Politika
            // pokusu považuje jakýkoli rozdíl mimo `previous <= now <= previous
            // + 360 s` za timeout, takže vlastní novější čtení hodin zde dalo
            // `trial_started > now` a první kontrola trial ukončila s nulovým
            // počtem vzorků. Učení EPP tak nikdy nedoběhlo, i když byl stroj
            // naprosto stabilní.
            self.trial_started = monotonic_now;
            self.last_sample = 0;
            self.invalid_samples = 0;
            self.phase_window_retries = 0;
            self.trial_window_retries = 0;
            self.baseline.clear();
            self.candidate.clear();
            self.reference.clear();
        }

        let Some(phase) = self.phase else {
            return REFERENCE_EPP;
        };
        if !plans_equal(current_plan, &self.plan)
            || functions.trial_timeout(self.trial_started, monotonic_now, frequency)
            || !self.lease.as_ref().is_some_and(ExperimentLease::is_valid)
        {
            self.abort_trial(functions, "plan changed, trial timed out or lease lost");
            return REFERENCE_EPP;
        }

        let target = phase.target();
        if active_epp != target {
            return target;
        }
        match functions.sample_due(self.last_sample, monotonic_now, frequency) {
            0 => return target,
            1 => {}
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        }

        let sample = match self.take_sample(cancellation) {
            SampleOutcome::Sample(sample) => sample,
            SampleOutcome::Cancelled => {
                self.abort_trial(functions, "canceled");
                return REFERENCE_EPP;
            }
            SampleOutcome::Failed => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        let sample_stamp = match qpc_now() {
            Ok(value) if value > 0 => value,
            _ => {
                self.abort_trial(functions, "failure");
                return REFERENCE_EPP;
            }
        };
        self.last_sample = sample_stamp;
        if functions.evidence(4, &sample.reason) == 1 {
            return target;
        }
        if self.sample_blocker(functions, &sample).unwrap_or(1) != 0 {
            self.invalid_samples = self.invalid_samples.saturating_add(1);
            if self.invalid_samples >= MAX_INVALID_SAMPLES {
                self.abort_trial(functions, "samples not comparable");
                return REFERENCE_EPP;
            }
            return target;
        }

        self.window_mut(phase).push(sample);
        if self.window(phase).len() < SAMPLES_PER_WINDOW {
            return target;
        }
        let owned_window = ffi_window(self.window(phase));
        let window = ffi_values(&owned_window);
        let blocker = match functions.window_blocker(&window) {
            Ok(0) => None,
            Ok(code) => Some(functions.performance_reason(code)),
            Err(_) => Some(EVIDENCE_UNAVAILABLE.to_owned()),
        };
        if let Some(blocker) = blocker {
            if functions
                .window_can_retry(
                    &blocker,
                    self.phase_window_retries,
                    self.trial_window_retries,
                )
                .unwrap_or(false)
            {
                self.phase_window_retries = self.phase_window_retries.saturating_add(1);
                self.trial_window_retries = self.trial_window_retries.saturating_add(1);
                self.window_mut(phase).clear();
                self.invalid_samples = 0;
                return target;
            }
            self.abort_trial(functions, &format!("noisy or incomplete window: {blocker}"));
            return REFERENCE_EPP;
        }

        self.phase_window_retries = 0;
        if phase == Phase::A1 {
            self.phase = Some(Phase::B);
            return CANDIDATE_EPP;
        }
        if phase == Phase::B {
            self.phase = Some(Phase::A2);
            return REFERENCE_EPP;
        }

        let baseline_owned = ffi_window(&self.baseline);
        let candidate_owned = ffi_window(&self.candidate);
        let reference_owned = ffi_window(&self.reference);
        let baseline = ffi_values(&baseline_owned);
        let candidate = ffi_values(&candidate_owned);
        let reference = ffi_values(&reference_owned);
        let (reason, improvement) = functions
            .compare(&baseline, &candidate, &reference)
            .unwrap_or((-1, 0.0));
        let accepted = reason == 0;
        let verdict_reason = if accepted {
            format!(
                "A/B/A fixed-work improvement {improvement:.1}% with stable workload; memory/scheduler guards passed"
            )
        } else if reason == -1 {
            EVIDENCE_UNAVAILABLE.to_owned()
        } else {
            functions.performance_reason(reason)
        };
        let thermal = functions
            .window_median(&baseline, 4)
            .ok()
            .zip(functions.window_median(&candidate, 4).ok())
            .zip(functions.window_median(&reference, 4).ok())
            .is_some_and(|((a, b), r)| functions.thermal_guard(a, b, r));

        if accepted && thermal {
            if cancellation.is_cancelled() {
                self.abort_trial(functions, "canceled");
                return REFERENCE_EPP;
            }
            let approved = SavedEppState {
                plan: self.plan.clone(),
                windows_build,
                epp: CANDIDATE_EPP,
                checked_utc: DotNetDateTime::utc_now(),
                evidence: verdict_reason.clone(),
                cpu_identity: self.cpu_identity.clone(),
            };
            let persisted = self.store(&approved);
            let verified = functions
                .identity_verified(&approved, &self.cpu_identity)
                .unwrap_or(false);
            if !functions.activate(true, true, persisted) || !verified {
                let failure = SavedEppState {
                    plan: self.plan.clone(),
                    windows_build,
                    epp: REFERENCE_EPP,
                    checked_utc: DotNetDateTime::utc_now(),
                    evidence: "Trial interrupted: evidence persistence failure".to_owned(),
                    cpu_identity: String::new(),
                };
                let _ = self.store(&failure);
                self.saved = failure;
                self.end_trial();
                return REFERENCE_EPP;
            }
            self.saved = approved;
            self.end_trial();
            return CANDIDATE_EPP;
        }

        let inconclusive = !accepted && functions.evidence(0, &verdict_reason) == 1;
        let saved = SavedEppState {
            plan: self.plan.clone(),
            windows_build,
            epp: REFERENCE_EPP,
            checked_utc: DotNetDateTime::utc_now(),
            evidence: if inconclusive {
                format!("Trial inconclusive: {verdict_reason}")
            } else if accepted {
                "candidate thermal regression".to_owned()
            } else {
                verdict_reason
            },
            cpu_identity: String::new(),
        };
        let _ = self.store(&saved);
        self.saved = saved;
        self.end_trial();
        REFERENCE_EPP
    }

    pub(super) fn take_sample(&mut self, cancellation: &CancellationToken) -> SampleOutcome {
        let Some(probe) = self.probe.as_mut() else {
            return SampleOutcome::Failed;
        };
        probe.sample(cancellation)
    }

    pub(super) fn sample_blocker(&self, functions: Functions, sample: &Sample) -> io::Result<i32> {
        let sample = FfiSample::new(sample);
        functions.sample_blocker(&sample.value)
    }

    pub(super) fn window(&self, phase: Phase) -> &[Sample] {
        match phase {
            Phase::A1 => &self.baseline,
            Phase::B => &self.candidate,
            Phase::A2 => &self.reference,
        }
    }

    pub(super) fn window_mut(&mut self, phase: Phase) -> &mut Vec<Sample> {
        match phase {
            Phase::A1 => &mut self.baseline,
            Phase::B => &mut self.candidate,
            Phase::A2 => &mut self.reference,
        }
    }

    pub(super) fn abort_trial(&mut self, functions: Functions, reason: &str) {
        let Some(phase) = self.phase else {
            return;
        };
        let early = functions.early_abort(
            phase.as_str(),
            self.baseline.len(),
            self.candidate.len(),
            self.reference.len(),
            reason,
        );
        let evidence = format!(
            "{}{reason}",
            if early {
                "Trial interrupted early: "
            } else {
                "Trial interrupted: "
            }
        );
        let saved = SavedEppState {
            plan: self.plan.clone(),
            windows_build: self
                .identity
                .as_ref()
                .map_or(0, |value| value.windows_build),
            epp: REFERENCE_EPP,
            checked_utc: DotNetDateTime::utc_now(),
            evidence,
            cpu_identity: String::new(),
        };
        let _ = self.store(&saved);
        self.saved = saved;
        self.end_trial();
    }

    pub(super) fn end_trial(&mut self) {
        if self.phase.is_some() && self.saved.checked_utc == DotNetDateTime::MIN_VALUE {
            let incomplete = SavedEppState {
                plan: String::new(),
                windows_build: 0,
                epp: REFERENCE_EPP,
                checked_utc: DotNetDateTime::utc_now(),
                evidence: "trial incomplete".to_owned(),
                cpu_identity: String::new(),
            };
            let _ = self.store(&incomplete);
            self.saved = incomplete;
        }
        self.phase = None;
        self.trial_started = 0;
        self.last_sample = 0;
        self.invalid_samples = 0;
        self.phase_window_retries = 0;
        self.trial_window_retries = 0;
        self.baseline.clear();
        self.candidate.clear();
        self.reference.clear();
        self.plan.clear();
        self.preflight_first = None;
        self.preflight_first_stamp = 0;
        self.lease = None;
    }
}

pub(crate) fn plans_equal(left: &str, right: &str) -> bool {
    left.eq_ignore_ascii_case(right)
        || left
            .chars()
            .flat_map(char::to_lowercase)
            .eq(right.chars().flat_map(char::to_lowercase))
}
