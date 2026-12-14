use super::*;
use crate::adaptive_power_types::PowerGuid;

pub(super) struct EppTickContext<'a> {
    pub(super) telemetry: &'a CpuTelemetrySample,
    pub(super) ai_smart_enabled: bool,
    pub(super) smoothness_allows_experiment: bool,
    pub(super) cancellation: &'a CancellationToken,
    pub(super) process_sample: &'a ProcessSample,
    pub(super) raw_load: f64,
    pub(super) load: f64,
    pub(super) real_idle: bool,
    pub(super) power_managed: bool,
    pub(super) desired: RuntimeMode,
}

pub(super) struct EppTickState {
    pub(super) now_stamp: i64,
    pub(super) verify_due: bool,
    pub(super) plan: Option<PowerGuid>,
    pub(super) actual_tuner_epp: i32,
    pub(super) tuner_epp_known: bool,
    pub(super) learned_epp: i32,
    pub(super) adaptive_transition: bool,
}

impl AdaptivePowerRuntimeService {
    pub(super) fn tick_epp_tuner(&mut self, ctx: &EppTickContext<'_>) -> io::Result<EppTickState> {
        let now_stamp = qpc_now()?;
        // QPC frekvence se brala jednou v `new()` a `unwrap_or(0)` z dočasného
        // selhání udělal trvalý stav: `power_refresh_due` s frekvencí 0 vrací
        // legální „ne“, takže 30s ověřování ani samooprava základu by už nikdy
        // neběhly a bez jediné logovací řádky. QPC právě odpověděl, tedy
        // frekvenci zkusíme znovu; při dalším selhání chybu hlásíme najevo.
        if self.frequency == 0 {
            self.frequency = qpc_frequency()?;
        }
        let verify_due = self.native.power_refresh_due(
            self.last_apply_stamp,
            now_stamp,
            self.frequency,
            REFRESH_INTERVAL_TICKS,
        )?;
        let plan = active_spanky_scheme(&self.native)?;
        let active_plan = if ctx.power_managed { plan.as_ref() } else { None };
        let tuner_plan_active = active_plan.is_some();
        let mut actual_tuner_epp = -1;
        let tuner_epp_known = if let Some(active_guid) = active_plan {
            read_ac_setting(&self.native, active_guid, EPP_SETTING)?.is_some_and(|value| {
                actual_tuner_epp = value;
                true
            })
        } else {
            false
        };
        let stable_balanced = self.epp_tuner.stable_balanced_window(
            ctx.desired == RuntimeMode::Balanced,
            self.mode == RuntimeMode::Balanced,
            self.last_mode_transition_stamp,
            now_stamp,
            self.frequency,
        );
        let learned_epp = self.epp_tuner.tick(
            tuner_plan_active && ctx.ai_smart_enabled && ctx.smoothness_allows_experiment,
            ctx.desired == RuntimeMode::Balanced,
            ctx.process_sample.game_active,
            ctx.real_idle,
            ctx.load,
            ctx.telemetry.celsius,
            plan.as_ref().map(ToString::to_string).as_deref(),
            actual_tuner_epp,
            stable_balanced,
            ctx.cancellation,
        );
        let adaptive_transition = ctx.desired == RuntimeMode::Balanced
            && tuner_plan_active
            && actual_tuner_epp != learned_epp;
        Ok(EppTickState {
            now_stamp,
            verify_due,
            plan,
            actual_tuner_epp,
            tuner_epp_known,
            learned_epp,
            adaptive_transition,
        })
    }

    pub(super) fn tick_transition_and_heal(
        &mut self,
        ctx: &EppTickContext<'_>,
        epp: &EppTickState,
        active_plan: Option<&PowerGuid>,
    ) -> io::Result<(bool, bool, i32)> {
        let cancellation = ctx.cancellation;
        let process_sample = ctx.process_sample;
        let raw_load = ctx.raw_load;
        let load = ctx.load;
        let desired = ctx.desired;
        let now_stamp = epp.now_stamp;
        let verify_due = epp.verify_due;
        let actual_tuner_epp = epp.actual_tuner_epp;
        let tuner_epp_known = epp.tuner_epp_known;
        let learned_epp = epp.learned_epp;
        let adaptive_transition = epp.adaptive_transition;
        let mut scheme_may_have_changed = false;
        let mut transition_boost_known = false;
        let mut transition_boost = -1;
        // Režimové náběhové cíle se počítají jednou za tick a používají je obě
        // cesty – mutace při přepnutí režimu i self-heal – aby léčil tutéž
        // cílovou hodnotu a nebojoval s právě přepnutým režimem.
        let ramp = self.profile.ramp_targets(desired);

        if let Some(active_guid) =
            active_plan.filter(|_| desired != self.mode || verify_due || adaptive_transition)
        {
            let (mut target_epp, target_boost) =
                self.native.power_mode_values(desired.ordinal())?;
            if desired == RuntimeMode::Balanced {
                target_epp = learned_epp;
            }
            let current_epp = actual_tuner_epp;
            let current_boost = read_ac_setting(&self.native, active_guid, BOOST_SETTING)?;
            transition_boost_known = current_boost.is_some();
            transition_boost = current_boost.unwrap_or(-1);
            let mut target_epp_confirmed = tuner_epp_known && current_epp == target_epp;
            let mut native_transition_verified = false;
            let mode_changing = desired != self.mode;
            if (tuner_epp_known && current_epp != target_epp)
                || (transition_boost_known && transition_boost != target_boost)
                || mode_changing
            {
                let suppress_boost = is_setting_suppressed(active_guid, BOOST_SETTING)?;
                let epp_or_boost_due = self.native.power_mutation_due(
                    tuner_epp_known,
                    current_epp,
                    target_epp,
                    true,
                    transition_boost_known,
                    transition_boost,
                    target_boost,
                    suppress_boost,
                )?;
                if (epp_or_boost_due || mode_changing)
                    && active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid)
                {
                    scheme_may_have_changed = true;
                    let applied = apply_mode(
                        &self.native,
                        active_guid,
                        target_epp,
                        target_boost,
                        &self.profile,
                        &ramp,
                        cancellation,
                    )?;
                    if applied {
                        let applied_epp =
                            read_ac_setting(&self.native, active_guid, EPP_SETTING)?.unwrap_or(-1);
                        let applied_boost =
                            read_ac_setting(&self.native, active_guid, BOOST_SETTING)?
                                .unwrap_or(-1);
                        target_epp_confirmed = applied_epp == target_epp;
                        native_transition_verified = mode_changing && target_epp_confirmed;
                        logging::info(
                            "power",
                            format!(
                                "ADAPTIVE_POWER mode={} load={load:.1}% raw={raw_load:.1}% game={} epp={applied_epp} boost={applied_boost} inc={} check={} dec={} coreMin={} blocker={}",
                                desired.name(),
                                process_sample.game_active,
                                ramp.inc_threshold,
                                ramp.perf_check_ms,
                                ramp.dec_time,
                                ramp.core_min,
                                self.last_blocker
                            ),
                        );
                    } else if epp_or_boost_due {
                        target_epp_confirmed = false;
                    }
                }
            }
            let mode_changed = desired != self.mode;
            let same_plan =
                !mode_changed || active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid);
            if self.native.power_observed_mode_commit(
                mode_changed,
                target_epp_confirmed,
                same_plan,
            )? {
                if mode_changed {
                    let transitioned = DotNetDateTime::utc_now();
                    if self.mode == RuntimeMode::Idle && desired != RuntimeMode::Idle {
                        self.last_idle_exit_utc = transitioned;
                    }
                    self.last_mode_transition_utc = transitioned;
                    self.last_mode_transition_stamp = qpc_now()?;
                    if native_transition_verified {
                        self.verified_transitions = self.verified_transitions.saturating_add(1);
                    }
                }
                self.mode = desired;
            }
            self.last_apply_stamp = now_stamp;
        }

        if let Some(active_guid) = active_plan {
            if self.native.power_refresh_due(
                self.last_base_heal_stamp,
                now_stamp,
                self.frequency,
                REFRESH_INTERVAL_TICKS,
            )? && active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid)
            {
                let started = Instant::now();
                let repaired = ensure_base_settings(
                    &self.native,
                    active_guid,
                    &self.profile,
                    &ramp,
                    cancellation,
                )?;
                let elapsed_ms = started.elapsed().as_secs_f64() * 1000.0;
                if elapsed_ms >= 200.0 {
                    logging::info(
                        "power",
                        format!("ADAPTIVE_BASE_HEAL_SLOW ms={elapsed_ms:.1} repaired={repaired}"),
                    );
                }
                scheme_may_have_changed = true;
                self.last_base_heal_stamp = qpc_now()?;
            }
        }
        Ok((scheme_may_have_changed, transition_boost_known, transition_boost))
    }

    pub(super) fn tick_status_reads(&self, plan: Option<PowerGuid>, actual_tuner_epp: i32, tuner_epp_known: bool, scheme_may_have_changed: bool, transition_boost_known: bool, transition_boost: i32) -> io::Result<(Option<PowerGuid>, i32, i32)> {
        let status_guid = if scheme_may_have_changed {
            active_spanky_scheme(&self.native)?
        } else {
            plan
        };
        let mut current_epp = -1;
        let mut current_boost = -1;
        if let Some(guid) = status_guid.as_ref() {
            let status_text = guid.to_string();
            let preflight_text = plan.as_ref().map(ToString::to_string);
            if self.native.power_status_reuse(
                tuner_epp_known,
                scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_epp = actual_tuner_epp;
            } else {
                current_epp = read_ac_setting(&self.native, guid, EPP_SETTING)?.unwrap_or(-1);
            }
            if self.native.power_status_reuse(
                transition_boost_known,
                scheme_may_have_changed,
                Some(&status_text),
                preflight_text.as_deref(),
            )? {
                current_boost = transition_boost;
            } else {
                current_boost = read_ac_setting(&self.native, guid, BOOST_SETTING)?.unwrap_or(-1);
            }
        }
        Ok((status_guid, current_epp, current_boost))
    }
}

