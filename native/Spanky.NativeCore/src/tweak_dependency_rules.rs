use std::panic::catch_unwind;

const VALID_STATE_BITS: u16 = 0x03ff;

const RSS_GLOBAL: u16 = 1 << 0;
const RSS_REGISTRY: u16 = 1 << 1;
const VBS: u16 = 1 << 2;
const HVCI: u16 = 1 << 3;
const HYPERVISOR: u16 = 1 << 4;
const PENDING_SHIFT: u32 = 5;

/// Present bits plus the pending bit that must sit next to them.
struct PresenceRule {
    present: u16,
    absent: u16,
    pending: u16,
    pending_absent: u16,
    issue_bit: u8,
}

/// Two features present whose pending answers must disagree.
struct DriftRule {
    present: u16,
    first: u16,
    second: u16,
    issue_bit: u8,
}

const PRESENCE_RULES: [PresenceRule; 2] = [
    // VBS and HVCI present, VBS pending and HVCI not: a stale mismatch.
    PresenceRule {
        present: VBS | HVCI,
        absent: 0,
        pending: VBS,
        pending_absent: HVCI,
        issue_bit: 0b0010,
    },
    // VBS present and pending while HVCI is absent at all.
    PresenceRule {
        present: VBS,
        absent: HVCI,
        pending: VBS,
        pending_absent: 0,
        issue_bit: 0b0100,
    },
];

const DRIFT_RULES: [DriftRule; 2] = [
    DriftRule {
        present: RSS_GLOBAL | RSS_REGISTRY,
        first: RSS_GLOBAL,
        second: RSS_REGISTRY,
        issue_bit: 0b0001,
    },
    DriftRule {
        present: HYPERVISOR | VBS,
        first: HYPERVISOR,
        second: VBS,
        issue_bit: 0b1000,
    },
];

fn dependency_issue_mask(state: u16) -> Option<u8> {
    let (present, pending) = split_dependency_state(state)?;
    let mut mask = 0;
    for rule in &DRIFT_RULES {
        if drift_rule_hits(rule, present, pending) {
            mask |= rule.issue_bit;
        }
    }
    for rule in &PRESENCE_RULES {
        if presence_rule_hits(rule, present, pending) {
            mask |= rule.issue_bit;
        }
    }
    Some(mask)
}

/// Present bits and pending bits, or `None` for an impossible combination.
fn split_dependency_state(state: u16) -> Option<(u16, u16)> {
    if state & !VALID_STATE_BITS != 0 {
        return None;
    }
    let present = state & 0x001f;
    let pending = (state >> PENDING_SHIFT) & 0x001f;
    if pending & !present != 0 {
        return None;
    }
    Some((present, pending))
}

fn drift_rule_hits(rule: &DriftRule, present: u16, pending: u16) -> bool {
    present & rule.present == rule.present
        && (pending & rule.first == rule.first) != (pending & rule.second == rule.second)
}

fn presence_rule_hits(rule: &PresenceRule, present: u16, pending: u16) -> bool {
    present & rule.present == rule.present
        && present & rule.absent == 0
        && pending & rule.pending == rule.pending
        && pending & rule.pending_absent == 0
}

#[no_mangle]
pub extern "C" fn spanky_tweak_dependency_issue_mask(state: u16) -> i32 {
    catch_unwind(|| dependency_issue_mask(state).map_or(-1, i32::from)).unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn state(present: u16, pending: u16) -> u16 {
        present | (pending << PENDING_SHIFT)
    }

    #[test]
    fn a_consistent_state_raises_no_issue() {
        assert_eq!(dependency_issue_mask(0), Some(0));
        // Every present bit is also pending: nothing is drifting or stale.
        let all = RSS_GLOBAL | RSS_REGISTRY | VBS | HVCI | HYPERVISOR;
        assert_eq!(dependency_issue_mask(state(all, all)), Some(0));
        // Pending equal on both sides is not drift.
        assert_eq!(
            dependency_issue_mask(state(RSS_GLOBAL | RSS_REGISTRY, RSS_GLOBAL | RSS_REGISTRY)),
            Some(0)
        );
    }

    #[test]
    fn each_rule_raises_its_own_bit() {
        assert_eq!(
            dependency_issue_mask(state(RSS_GLOBAL | RSS_REGISTRY, RSS_GLOBAL)),
            Some(0b0001)
        );
        assert_eq!(dependency_issue_mask(state(VBS | HVCI, VBS)), Some(0b0010));
        assert_eq!(dependency_issue_mask(state(VBS, VBS)), Some(0b0100));
        assert_eq!(
            dependency_issue_mask(state(HYPERVISOR | VBS, HYPERVISOR)),
            Some(0b1000)
        );
    }

    #[test]
    fn impossible_states_are_refused() {
        // Bits outside the known dependency set.
        assert_eq!(dependency_issue_mask(0x0400), None);
        // A pending bit without its present bit.
        assert_eq!(dependency_issue_mask(VBS << PENDING_SHIFT), None);
        // A pending high bit that is not a known dependency either.
        assert_eq!(dependency_issue_mask(1 << 10), None);
    }

    #[test]
    fn the_ffi_answers_the_mask_or_minus_one() {
        assert_eq!(spanky_tweak_dependency_issue_mask(state(VBS, VBS)), 0b0100);
        assert_eq!(spanky_tweak_dependency_issue_mask(0), 0);
        assert_eq!(spanky_tweak_dependency_issue_mask(1 << 15), -1);
    }
}
