use super::text::{ascii_contains, exact_ascii, ordinal_unit, text};
use super::MAX_COMPONENTS;
use super::MAX_NAME;
use super::MAX_PROCESSES;
use super::MAX_TEXT;
use crate::net_semantics::copy_units;
use std::collections::HashSet;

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
        if is_observed && cpu >= 0.05 && !self.record_component(name) {
            return false;
        }
        if is_ignored(cpu, name, is_observed) {
            return true;
        }
        self.select(id, name, cpu)
    }

    fn record_component(&mut self, name: &[u16]) -> bool {
        if !self.fold_name(name) {
            return false;
        }
        if self.component_names.contains(&self.fold_scratch) {
            return true;
        }
        let added_units = name.len() + usize::from(!self.components.is_empty());
        if self.components.len() >= MAX_COMPONENTS || self.component_units + added_units > MAX_TEXT
        {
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

    fn fold_name(&mut self, name: &[u16]) -> bool {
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

    fn select(&mut self, id: i32, name: &[u16], cpu: f64) -> bool {
        if self.selected == 0 || cpu > self.first.cpu {
            std::mem::swap(&mut self.first, &mut self.second);
            if !self.first.assign(id, cpu, name) {
                return false;
            }
            self.selected = (self.selected + 1).min(2);
            return true;
        }
        if self.selected == 1 || cpu > self.second.cpu {
            if !self.second.assign(id, cpu, name) {
                return false;
            }
            self.selected = 2;
        }
        true
    }
}

// Items that never compete for the process ranking.
fn is_ignored(cpu: f64, name: &[u16], is_observed: bool) -> bool {
    cpu.partial_cmp(&0.1).is_none_or(|order| order.is_lt())
        || is_observed
        || exact_ascii(name, b"Idle")
        || ascii_contains(name, b"Spanky")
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

pub(crate) unsafe fn state<'a>(
    handle: *mut CandidateAccumulator,
) -> Option<&'a mut CandidateAccumulator> {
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
