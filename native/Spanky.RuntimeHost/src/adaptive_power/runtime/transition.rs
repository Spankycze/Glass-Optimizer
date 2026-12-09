use std::io;
use std::time::Instant;

use super::{AdaptivePowerRuntimeService, REFRESH_INTERVAL_TICKS};
use crate::adaptive_power::ownership::{
    active_spanky_scheme, apply_mode, ensure_base_settings, is_setting_suppressed, read_ac_setting,
    BOOST_SETTING, EPP_SETTING,
};
use crate::adaptive_power::profile::AdaptiveRampTargets;
use crate::adaptive_power_types::{PowerGuid, RuntimeMode};
use crate::cancel::CancellationToken;
use crate::logging;
use crate::time::{qpc_now, DotNetDateTime};

/// Vstupy jednoho rozhodnutí o mutaci plánu; drží je pohromadě, protože je
/// potřebuje jak přepnutí režimu, tak navazující self-heal základu.
pub(super) struct TransitionInput<'a> {
    pub(super) plan: Option<&'a PowerGuid>,
    pub(super) desired: RuntimeMode,
    pub(super) verify_due: bool,
    pub(super) adaptive_transition: bool,
    pub(super) learned_epp: i32,
    pub(super) actual_epp: i32,
    pub(super) epp_known: bool,
    pub(super) game_active: bool,
    pub(super) load: f64,
    pub(super) raw_load: f64,
    pub(super) ramp: &'a AdaptiveRampTargets,
    pub(super) now_stamp: i64,
    pub(super) cancellation: &'a CancellationToken,
}

pub(super) struct TransitionOutcome {
    pub(super) scheme_may_have_changed: bool,
    pub(super) boost_known: bool,
    pub(super) boost: i32,
}

impl TransitionOutcome {
    fn untouched() -> Self {
        Self {
            scheme_may_have_changed: false,
            boost_known: false,
            boost: -1,
        }
    }
}

impl AdaptivePowerRuntimeService {
    pub(super) fn apply_transition(
        &mut self,
        input: &TransitionInput<'_>,
    ) -> io::Result<TransitionOutcome> {
        let mut outcome = TransitionOutcome::untouched();
        let Some(active_guid) = input.plan.filter(|_| {
            input.desired != self.mode || input.verify_due || input.adaptive_transition
        }) else {
            return Ok(outcome);
        };
        let (mut target_epp, target_boost) =
            self.native.power_mode_values(input.desired.ordinal())?;
        if input.desired == RuntimeMode::Balanced {
            target_epp = input.learned_epp;
        }
        let current_epp = input.actual_epp;
        let current_boost = read_ac_setting(&self.native, active_guid, BOOST_SETTING)?;
        outcome.boost_known = current_boost.is_some();
        outcome.boost = current_boost.unwrap_or(-1);
        let mut target_epp_confirmed = input.epp_known && current_epp == target_epp;
        let mut native_transition_verified = false;
        let mode_changing = input.desired != self.mode;
        if (input.epp_known && current_epp != target_epp)
            || (outcome.boost_known && outcome.boost != target_boost)
            || mode_changing
        {
            let suppress_boost = is_setting_suppressed(active_guid, BOOST_SETTING)?;
            let epp_or_boost_due = self.native.power_mutation_due(
                input.epp_known,
                current_epp,
                target_epp,
                true,
                outcome.boost_known,
                outcome.boost,
                target_boost,
                suppress_boost,
            )?;
            if (epp_or_boost_due || mode_changing)
                && active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid)
            {
                outcome.scheme_may_have_changed = true;
                let applied = apply_mode(
                    &self.native,
                    active_guid,
                    target_epp,
                    target_boost,
                    &self.profile,
                    input.ramp,
                    input.cancellation,
                )?;
                if applied {
                    let applied_epp =
                        read_ac_setting(&self.native, active_guid, EPP_SETTING)?.unwrap_or(-1);
                    let applied_boost =
                        read_ac_setting(&self.native, active_guid, BOOST_SETTING)?.unwrap_or(-1);
                    target_epp_confirmed = applied_epp == target_epp;
                    native_transition_verified = mode_changing && target_epp_confirmed;
                    logging::info(
                        "power",
                        format!(
                            "ADAPTIVE_POWER mode={} load={:.1}% raw={:.1}% game={} epp={applied_epp} boost={applied_boost} inc={} check={} dec={} coreMin={} blocker={}",
                            input.desired.name(),
                            input.load,
                            input.raw_load,
                            input.game_active,
                            input.ramp.inc_threshold,
                            input.ramp.perf_check_ms,
                            input.ramp.dec_time,
                            input.ramp.core_min,
                            self.last_blocker
                        ),
                    );
                } else if epp_or_boost_due {
                    target_epp_confirmed = false;
                }
            }
        }
        let mode_changed = input.desired != self.mode;
        let same_plan =
            !mode_changed || active_spanky_scheme(&self.native)?.as_ref() == Some(active_guid);
        if self
            .native
            .power_observed_mode_commit(mode_changed, target_epp_confirmed, same_plan)?
        {
            if mode_changed {
                let transitioned = DotNetDateTime::utc_now();
                if self.mode == RuntimeMode::Idle && input.desired != RuntimeMode::Idle {
                    self.last_idle_exit_utc = transitioned;
                }
                self.last_mode_transition_utc = transitioned;
                self.last_mode_transition_stamp = qpc_now()?;
                if native_transition_verified {
                    self.verified_transitions = self.verified_transitions.saturating_add(1);
                }
            }
            self.mode = input.desired;
        }
        self.last_apply_stamp = input.now_stamp;
        Ok(outcome)
    }

    pub(super) fn heal_base_settings(
        &mut self,
        plan: Option<&PowerGuid>,
        ramp: &AdaptiveRampTargets,
        now_stamp: i64,
        cancellation: &CancellationToken,
    ) -> io::Result<bool> {
        let Some(active_guid) = plan else {
            return Ok(false);
        };
        if !self.native.power_refresh_due(
            self.last_base_heal_stamp,
            now_stamp,
            self.frequency,
            REFRESH_INTERVAL_TICKS,
        )? || active_spanky_scheme(&self.native)?.as_ref() != Some(active_guid)
        {
            return Ok(false);
        }
        let started = Instant::now();
        let repaired =
            ensure_base_settings(&self.native, active_guid, &self.profile, ramp, cancellation)?;
        let elapsed_ms = started.elapsed().as_secs_f64() * 1000.0;
        if elapsed_ms >= 200.0 {
            logging::info(
                "power",
                format!("ADAPTIVE_BASE_HEAL_SLOW ms={elapsed_ms:.1} repaired={repaired}"),
            );
        }
        self.last_base_heal_stamp = qpc_now()?;
        Ok(true)
    }
}
