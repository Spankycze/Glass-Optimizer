//! Stateful candidate accumulator behind an opaque FFI handle.

use std::collections::HashSet;

use super::text::{ascii_contains, exact_ascii, ordinal_unit, text};
use super::{MAX_COMPONENTS, MAX_NAME, MAX_PROCESSES, MAX_TEXT};
use crate::net_semantics::copy_units;

#[derive(Clone, Copy)]
enum Slot {
    None,
    First,
    Second,
}

fn wants_component(cpu: f64, is_observed: bool) -> bool {
    is_observed && cpu >= 0.05
}

fn is_below_selection_cpu(cpu: f64) -> bool {
    cpu.partial_cmp(&0.1).is_none_or(|order| order.is_lt())
}

fn is_excluded_name(name: &[u16]) -> bool {
    exact_ascii(name, b"Idle") || ascii_contains(name, b"Spanky")
}

#[derive(Default)]
struct ProcessItem {
    id: i32,
    cpu: f64,
    name: Vec<u16>,
}

impl ProcessItem {
    fn assign(&mut self, id: i32, cpu: f64, name: &[u16]) -> bool {
        self.name.clear();
        if self.name.try_reserve(name.len()).is_err() {
            return false;
        }
        self.name.extend_from_slice(name);
        self.id = id;
        self.cpu = cpu;
        true
    }
}

pub struct CandidateAccumulator {
    valid: bool,
    total: f64,
    count: usize,
    component_units: usize,
    components: Vec<Vec<u16>>,
    component_names: HashSet<Vec<u16>>,
    fold_scratch: Vec<u16>,
    first: ProcessItem,
    second: ProcessItem,
    selected: u32,
}

impl CandidateAccumulator {
    fn reset(&mut self) {
        self.valid = true;
        self.total = 0.0;
        self.count = 0;
        self.component_units = 0;
        self.components.clear();
        self.component_names.clear();
        self.fold_scratch.clear();
        self.first.name.clear();
        self.second.name.clear();
        self.selected = 0;
    }

    fn add(&mut self, id: i32, name: &[u16], cpu: f64, is_observed: bool) -> bool {
        if self.count >= MAX_PROCESSES {
            return false;
        }
        self.count += 1;
        self.total += cpu; // Do not filter NaN/Infinity or change summation order.
        if wants_component(cpu, is_observed) && !self.remember_component(name) {
            return false;
        }
        if is_observed || is_below_selection_cpu(cpu) || is_excluded_name(name) {
            return true;
        }
        self.select(id, name, cpu)
    }

    // Keeps the name unless its case-insensitive group is already represented.
    fn remember_component(&mut self, name: &[u16]) -> bool {
        self.fold_into_scratch(name)
            && (self.component_names.contains(&self.fold_scratch) || self.store_component(name))
    }

    fn fold_into_scratch(&mut self, name: &[u16]) -> bool {
        self.fold_scratch.clear();
        if self.fold_scratch.try_reserve(name.len()).is_err() {
            return false;
        }
        let mut index = 0;
        while index < name.len() {
            let (first, second) = ordinal_unit(name, &mut index);
            self.fold_scratch.push(first);
            if let Some(second) = second {
                self.fold_scratch.push(second);
            }
        }
        true
    }

    fn store_component(&mut self, name: &[u16]) -> bool {
        let added_units = name.len() + usize::from(!self.components.is_empty());
        let needed_units = self.component_units + added_units;
        if self.components.len() >= MAX_COMPONENTS || needed_units > MAX_TEXT {
            return false;
        }
        if self.components.try_reserve(1).is_err() || self.component_names.try_reserve(1).is_err() {
            return false;
        }
        let (Some(original), Some(folded)) = (copy_units(name), copy_units(&self.fold_scratch))
        else {
            return false;
        };
        self.components.push(original); // Retain the first spelling in a case-insensitive group.
        self.component_names.insert(folded);
        self.component_units += added_units;
        true
    }

    fn select(&mut self, id: i32, name: &[u16], cpu: f64) -> bool {
        match self.slot_for(cpu) {
            Slot::First => {
                std::mem::swap(&mut self.first, &mut self.second);
                if !self.first.assign(id, cpu, name) {
                    return false;
                }
                self.selected = (self.selected + 1).min(2);
                true
            }
            Slot::Second => {
                if !self.second.assign(id, cpu, name) {
                    return false;
                }
                self.selected = 2;
                true
            }
            Slot::None => true,
        }
    }

    fn slot_for(&self, cpu: f64) -> Slot {
        if self.selected == 0 || cpu > self.first.cpu {
            return Slot::First;
        }
        if self.selected == 1 || cpu > self.second.cpu {
            return Slot::Second;
        }
        Slot::None
    }
}

// The handle owns all state and names. Calls must be serialized by its owner;
// no managed pointer is retained and only destroy releases the Box.
#[no_mangle]
pub extern "C" fn spanky_ai_accumulator_create() -> *mut CandidateAccumulator {
    Box::into_raw(Box::new(CandidateAccumulator {
        valid: true,
        total: 0.0,
        count: 0,
        component_units: 0,
        components: Vec::new(),
        component_names: HashSet::new(),
        fold_scratch: Vec::new(),
        first: ProcessItem::default(),
        second: ProcessItem::default(),
        selected: 0,
    }))
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_destroy(handle: *mut CandidateAccumulator) {
    if !handle.is_null() && handle.is_aligned() {
        drop(Box::from_raw(handle));
    }
}

unsafe fn state<'a>(handle: *mut CandidateAccumulator) -> Option<&'a mut CandidateAccumulator> {
    if handle.is_null() || !handle.is_aligned() {
        None
    } else {
        Some(&mut *handle)
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_reset(handle: *mut CandidateAccumulator) -> i32 {
    let Some(state) = state(handle) else {
        return 0;
    };
    state.reset();
    1
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_add(
    handle: *mut CandidateAccumulator,
    id: i32,
    name: *const u16,
    name_len: u32,
    cpu: f64,
    is_observed: u8,
) -> i32 {
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid {
        return 0;
    }
    let Some(name) = text(name, name_len, MAX_NAME) else {
        state.valid = false;
        return 0;
    };
    state.valid = is_observed <= 1 && state.add(id, name, cpu, is_observed == 1);
    i32::from(state.valid)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_total(
    handle: *mut CandidateAccumulator,
    total: *mut f64,
) -> i32 {
    if total.is_null() || !total.is_aligned() {
        return 0;
    }
    *total = f64::NAN;
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid {
        return 0;
    }
    *total = state.total;
    1
}

// Ordinal-sorted, pipe-joined component names. No NUL terminator. Query with
// null/0, then copy under the same owner lock. Return 1 on success.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_text(
    handle: *mut CandidateAccumulator,
    output: *mut u16,
    capacity: u32,
    length: *mut u32,
) -> i32 {
    if length.is_null() || !length.is_aligned() {
        return 0;
    }
    *length = 0;
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid {
        return 0;
    }
    let needed = state.component_units;
    *length = needed as u32;
    if output.is_null() {
        return i32::from(capacity == 0);
    }
    if !output.is_aligned() || (capacity as usize) < needed || capacity as usize > MAX_TEXT {
        return 0;
    }
    let target = std::slice::from_raw_parts_mut(output, needed);
    let mut offset = 0;
    // u16 lexical order is StringComparer.Ordinal, not Unicode scalar order.
    state.components.sort_unstable();
    for (index, name) in state.components.iter().enumerate() {
        if index != 0 {
            target[offset] = b'|' as u16;
            offset += 1;
        }
        target[offset..offset + name.len()].copy_from_slice(name);
        offset += name.len();
    }
    1
}

#[cfg(test)]
mod tests {
    use super::*;

    // Reuse the FFI constructor so the test starts from the state C# receives.
    fn accumulator() -> CandidateAccumulator {
        unsafe { *Box::from_raw(spanky_ai_accumulator_create()) }
    }

    fn units(value: &str) -> Vec<u16> {
        value.encode_utf16().collect()
    }

    #[test]
    fn selection_keeps_the_two_heaviest_rows() {
        let mut state = accumulator();
        assert!(state.add(1, &units("a"), 0.5, false));
        assert_eq!((state.selected, state.first.id, state.second.id), (1, 1, 0));
        // A lighter row still fills the free second slot, then a heavier one displaces it.
        assert!(state.add(2, &units("b"), 0.3, false));
        assert_eq!((state.selected, state.first.id, state.second.id), (2, 1, 2));
        assert!(state.add(3, &units("c"), 0.9, false));
        assert_eq!((state.selected, state.first.id, state.second.id), (2, 3, 1));
        assert!(state.add(4, &units("d"), 0.7, false));
        assert_eq!((state.selected, state.first.id, state.second.id), (2, 3, 4));
        // Lighter than both slots: nothing changes.
        assert!(state.add(5, &units("e"), 0.2, false));
        assert_eq!((state.selected, state.first.id, state.second.id), (2, 3, 4));
    }

    #[test]
    fn excluded_rows_and_low_load_never_take_a_selection_slot() {
        let mut state = accumulator();
        for (id, (name, cpu, observed)) in [
            ("Idle", 90.0, false),
            ("SpankyRuntimeHost", 90.0, false),
            ("nan", f64::NAN, false),
            ("low", 0.09, false),
            ("observed", 90.0, true),
        ]
        .into_iter()
        .enumerate()
        {
            assert!(state.add(id as i32, &units(name), cpu, observed));
        }
        assert_eq!(state.selected, 0);
        assert!(state.first.name.is_empty() && state.second.name.is_empty());
        // Only the observed row above the component threshold is remembered.
        assert_eq!(state.components, vec![units("observed")]);
    }

    #[test]
    fn observed_rows_below_the_threshold_are_counted_but_not_remembered() {
        let mut state = accumulator();
        assert!(state.add(1, &units("tiny"), 0.01, true));
        assert!(state.components.is_empty());
        assert_eq!((state.count, state.total), (1, 0.01));
    }

    #[test]
    fn a_case_insensitive_repeat_keeps_the_first_spelling() {
        let mut state = accumulator();
        assert!(state.add(1, &units("explorer"), 1.0, true));
        assert!(state.add(2, &units("EXPLORER"), 2.0, true));
        assert_eq!(state.components, vec![units("explorer")]);
        assert_eq!(state.component_units, units("explorer").len());
    }

    #[test]
    fn limits_stop_the_row_that_would_overflow() {
        let half = vec![b'x' as u16; MAX_TEXT / 2];
        let mut text_bound = accumulator();
        assert!(text_bound.add(1, &half, 1.0, true));
        let other = vec![b'y' as u16; half.len()];
        assert!(!text_bound.add(2, &other, 1.0, true));
        assert_eq!(text_bound.components.len(), 1);

        let mut count_bound = accumulator();
        for id in 0..MAX_PROCESSES {
            assert!(count_bound.add(id as i32, &[], 0.0, false));
        }
        assert!(!count_bound.add(1, &[], 0.0, false));
        assert_eq!(count_bound.count, MAX_PROCESSES);
    }
}
