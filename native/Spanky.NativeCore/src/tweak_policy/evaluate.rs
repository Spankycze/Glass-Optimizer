//! Policy verdict evaluation.

use super::codes::*;
use super::types::*;

pub(crate) fn evaluate_policy(input: TweakPolicyInput) -> Option<TweakPolicyEval> {
    if !policy_input_is_valid(&input) {
        return None;
    }
    let facts = PolicyFacts::from_input(&input);
    Some(TweakPolicyEval {
        verdict_code: facts.verdict_code(),
        can_edit: u8::from(facts.can_edit()),
        supported: u8::from(facts.supported),
        pending_lazy_check: u8::from(facts.pending_lazy_check),
        revalidate: u8::from(facts.revalidate),
    })
}

/// Every enum field must sit inside its published range.
pub(super) fn policy_input_is_valid(input: &TweakPolicyInput) -> bool {
    (EXEC_UNSUPPORTED..=EXEC_REQUIRES_ELEVATION).contains(&input.execution_state)
        && (RISK_SAFE..=RISK_ADVANCED).contains(&input.risk)
        && (VIEW_MODE_MANUAL..=VIEW_MODE_DIAGNOSTICS).contains(&input.view_mode)
}

/// The derived answers one verdict needs, computed once.
pub(super) struct PolicyFacts {
    pub(super) execution_state: i32,
    pub(super) risk: i32,
    pub(super) view_mode: i32,
    pub(super) supported: bool,
    pub(super) safe_recommended: bool,
    pub(super) pending_lazy_check: bool,
    pub(super) revalidate: bool,
    pub(super) has_last_error: bool,
}

impl PolicyFacts {
    pub(super) fn from_input(input: &TweakPolicyInput) -> Self {
        let is_loaded = input.is_loaded != 0;
        let supported = is_loaded && input.execution_state != EXEC_UNSUPPORTED;
        Self {
            execution_state: input.execution_state,
            risk: input.risk,
            view_mode: input.view_mode,
            supported,
            safe_recommended: input.recommended != 0 && input.risk != RISK_ADVANCED,
            pending_lazy_check: input.lazy_detect != 0
                && !is_loaded
                && input.execution_state != EXEC_FAILED
                && input.execution_state != EXEC_REQUIRES_ELEVATION,
            revalidate: supported && input.needs_revalidation != 0,
            has_last_error: input.has_last_error != 0,
        }
    }

    pub(super) fn can_edit(&self) -> bool {
        self.supported && self.view_mode != VIEW_MODE_DIAGNOSTICS
    }

    /// Verdict precedence, highest first, exactly as the managed rules order it.
    pub(super) fn verdict_code(&self) -> i32 {
        if self.revalidate {
            return VERDICT_NEEDS_REVALIDATION;
        }
        if self.pending_lazy_check {
            return VERDICT_CHECKING;
        }
        if self.execution_state == EXEC_REQUIRES_ELEVATION {
            return VERDICT_REQUIRES_ELEVATION;
        }
        if !self.supported {
            return VERDICT_UNSUPPORTED;
        }
        if self.execution_state == EXEC_REQUIRES_RESTART {
            return VERDICT_REQUIRES_RESTART;
        }
        if self.has_last_error || self.execution_state == EXEC_FAILED {
            return VERDICT_NEEDS_ATTENTION;
        }
        if self.safe_recommended {
            return VERDICT_RECOMMENDED;
        }
        if self.risk == RISK_ADVANCED {
            return VERDICT_ADVANCED;
        }
        VERDICT_MANUAL
    }
}
