use crate::net_semantics::fold_unit;
use std::collections::HashSet;

const MAX_NAME: usize = 32_768;
const MAX_TEXT: usize = 1_048_576;
const MAX_COMPONENTS: usize = 4096;
const MAX_PROCESSES: usize = 65_536;

#[repr(C)]
pub struct PageCacheEntry {
    section: *const u16,
    updated: i64,
    section_len: i32,
}

#[no_mangle]
pub extern "C" fn spanky_ui_page_cache_capacity(
    count: i32,
    max_pages: i32,
    max_evictions: i32,
) -> i32 {
    if count <= max_pages || max_evictions <= 0 {
        return 0;
    }
    count.wrapping_sub(max_pages).min(max_evictions).min(count)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ui_page_cache_evictions(
    entries: *const PageCacheEntry,
    count: i32,
    current: *const u16,
    current_len: i32,
    target: *const u16,
    target_len: i32,
    max_pages: i32,
    max_evictions: i32,
    output: *mut i32,
    capacity: u32,
) -> i32 {
    let desired = spanky_ui_page_cache_capacity(count, max_pages, max_evictions);
    if desired <= 0 {
        return desired;
    }
    if count < 0
        || count as usize > MAX_PROCESSES
        || entries.is_null()
        || !entries.is_aligned()
        || output.is_null()
        || !output.is_aligned()
        || current_len < -1
        || target_len < -1
    {
        return -1;
    }
    let (Some(current), Some(target)) = (
        priority_text(current, current_len.max(0) as u32),
        priority_text(target, target_len.max(0) as u32),
    ) else {
        return -1;
    };
    let entries = std::slice::from_raw_parts(entries, count as usize);
    for entry in entries {
        if entry.section_len < -1
            || priority_text(entry.section, entry.section_len.max(0) as u32).is_none()
        {
            return -1;
        }
    }
    let eligible = |entry: &PageCacheEntry| {
        let section = priority_text(entry.section, entry.section_len.max(0) as u32).unwrap();
        !((entry.section_len == -1) == (current_len == -1) && ordinal_equal(section, current))
            && !((entry.section_len == -1) == (target_len == -1) && ordinal_equal(section, target))
    };
    let selected_count = desired.min(entries.iter().filter(|entry| eligible(entry)).count() as i32);
    if selected_count as u32 > capacity {
        return -1;
    }
    let mut previous: Option<usize> = None;
    for selected in 0..selected_count as usize {
        let mut oldest: Option<usize> = None;
        for (index, entry) in entries.iter().enumerate() {
            if !eligible(entry) {
                continue;
            }
            if previous.is_some_and(|p| {
                entry.updated < entries[p].updated
                    || (entry.updated == entries[p].updated && index <= p)
            }) {
                continue;
            }
            if oldest.is_none_or(|p| {
                entry.updated < entries[p].updated
                    || (entry.updated == entries[p].updated && index < p)
            }) {
                oldest = Some(index);
            }
        }
        let Some(oldest) = oldest else {
            return -1;
        };
        *output.add(selected) = oldest as i32;
        previous = Some(oldest);
    }
    selected_count
}

unsafe fn text<'a>(ptr: *const u16, len: u32, limit: usize) -> Option<&'a [u16]> {
    if len as usize > limit || ptr.is_null() || !ptr.is_aligned() {
        return None;
    }
    Some(std::slice::from_raw_parts(ptr, len as usize))
}

fn exact_ascii(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len() && value.iter().zip(expected).all(|(&a, &b)| a == b as u16)
}

fn ascii_equal(value: &[u16], expected: &[u8]) -> bool {
    value.len() == expected.len()
        && value
            .iter()
            .zip(expected)
            .all(|(&a, &b)| a <= 0x7f && (a as u8).eq_ignore_ascii_case(&b))
}

fn ascii_contains(value: &[u16], expected: &[u8]) -> bool {
    expected.is_empty()
        || value
            .windows(expected.len())
            .any(|w| ascii_equal(w, expected))
}

// OrdinalIgnoreCase is NOT char.ToUpperInvariant for U+0131/U+017F.
// Keep unpaired surrogates verbatim; fold supplementary scalar pairs together.
fn ordinal_unit(value: &[u16], index: &mut usize) -> (u16, Option<u16>) {
    let unit = value[*index];
    *index += 1;
    if (0xd800..=0xdbff).contains(&unit) && *index < value.len() {
        let low = value[*index];
        if (0xdc00..=0xdfff).contains(&low) {
            *index += 1;
            let scalar = 0x10000 + (((unit as u32 - 0xd800) << 10) | (low as u32 - 0xdc00));
            if let Some(ch) = char::from_u32(scalar) {
                let mut upper = ch.to_uppercase();
                if let Some(first) = upper.next() {
                    if upper.next().is_none() && first as u32 >= 0x10000 {
                        let folded = first as u32 - 0x10000;
                        return (
                            0xd800 + (folded >> 10) as u16,
                            Some(0xdc00 + (folded & 0x3ff) as u16),
                        );
                    }
                }
            }
            return (unit, Some(low));
        }
    }
    (
        if matches!(unit, 0x0131 | 0x017f) {
            unit
        } else {
            fold_unit(unit)
        },
        None,
    )
}

pub(crate) fn ordinal_equal(left: &[u16], right: &[u16]) -> bool {
    if left.len() != right.len() {
        return false;
    }
    let (mut l, mut r) = (0, 0);
    while l < left.len() && r < right.len() {
        if ordinal_unit(left, &mut l) != ordinal_unit(right, &mut r) {
            return false;
        }
    }
    l == left.len() && r == right.len()
}

fn ordinal_contains(value: &[u16], needle: &[u16]) -> bool {
    needle.is_empty()
        || value
            .windows(needle.len())
            .any(|w| ordinal_equal(w, needle))
}

fn priority_search_ui(name: &[u16]) -> bool {
    [
        b"SearchHost".as_slice(),
        b"SearchApp",
        b"SearchUI",
        b"StartMenuExperienceHost",
    ]
    .iter()
    .any(|expected| ascii_equal(name, expected))
}

fn priority_indexer(name: &[u16]) -> bool {
    [
        b"SearchIndexer".as_slice(),
        b"SearchProtocolHost",
        b"SearchFilterHost",
    ]
    .iter()
    .any(|expected| ascii_equal(name, expected))
}

unsafe fn priority_text<'a>(name: *const u16, length: u32) -> Option<&'a [u16]> {
    if length == 0 {
        Some(&[])
    } else {
        text(name, length, MAX_NAME)
    }
}

fn priority_path_matches(path: &[u16], root: &[u16], suffix: &[u8]) -> bool {
    if root.is_empty() {
        return false;
    }
    let separator = !matches!(root.last(), Some(0x2f | 0x5c));
    let offset = root.len() + usize::from(separator);
    path.len() == offset + suffix.len()
        && ordinal_equal(&path[..root.len()], root)
        && (!separator || path[root.len()] == 0x5c)
        && ascii_equal(&path[offset..], suffix)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_priority_trusted_path(
    name: *const u16,
    name_len: u32,
    path: *const u16,
    path_len: u32,
    windows: *const u16,
    windows_len: u32,
    program_files: *const u16,
    program_files_len: u32,
    program_files_x86: *const u16,
    program_files_x86_len: u32,
    local: *const u16,
    local_len: u32,
) -> i32 {
    let (
        Some(name),
        Some(path),
        Some(windows),
        Some(program_files),
        Some(program_files_x86),
        Some(local),
    ) = (
        priority_text(name, name_len),
        priority_text(path, path_len),
        priority_text(windows, windows_len),
        priority_text(program_files, program_files_len),
        priority_text(program_files_x86, program_files_x86_len),
        priority_text(local, local_len),
    )
    else {
        return -1;
    };
    for (process, executable) in [
        (
            b"SearchIndexer".as_slice(),
            b"System32\\SearchIndexer.exe".as_slice(),
        ),
        (b"SearchProtocolHost", b"System32\\SearchProtocolHost.exe"),
        (b"SearchFilterHost", b"System32\\SearchFilterHost.exe"),
    ] {
        if ascii_equal(name, process) {
            return i32::from(priority_path_matches(path, windows, executable));
        }
    }
    let (suffix, local_suffix): (&[u8], &[u8]) = if ascii_equal(name, b"qbittorrent") {
        (b"qBittorrent\\qbittorrent.exe", b"")
    } else if ascii_equal(name, b"OneDrive") {
        (
            b"Microsoft OneDrive\\OneDrive.exe",
            b"Microsoft\\OneDrive\\OneDrive.exe",
        )
    } else if ascii_equal(name, b"Dropbox") {
        (
            b"Dropbox\\Client\\Dropbox.exe",
            b"Dropbox\\Client\\Dropbox.exe",
        )
    } else {
        return 0;
    };
    i32::from(
        priority_path_matches(path, program_files, suffix)
            || priority_path_matches(path, program_files_x86, suffix)
            || (!local_suffix.is_empty() && priority_path_matches(path, local, local_suffix)),
    )
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_power_status_reuse(
    known: u8,
    mutated: u8,
    status: *const u16,
    status_len: u32,
    preflight: *const u16,
    preflight_len: u32,
) -> i32 {
    if known == 0 || mutated != 0 {
        return 0;
    }
    let (Some(status), Some(preflight)) = (
        priority_text(status, status_len),
        priority_text(preflight, preflight_len),
    ) else {
        return -1;
    };
    let blank = status
        .iter()
        .all(|&c| char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace));
    i32::from(!blank && ordinal_equal(status, preflight))
}

fn candidate_group(id: &[u16]) -> i32 {
    const GROUPS: &[&[&[u8]]] = &[
        &[b"perf.synthetic"],
        &[b"sys.inventory", b"sys.ait"],
        &[
            b"ui.thumbcache",
            b"ui.nonetworkthumbsdb",
            b"ui.syncpromo",
            b"privacy.explorerpromo",
        ],
        &[
            b"ui.searchfeed",
            b"ui.searchhistory",
            b"ui.searchmsa",
            b"ui.searchaad",
            b"ui.searchlocation",
            b"privacy.websearch",
            b"privacy.searchhl",
            b"privacy.cloudsearch",
        ],
        &[
            b"ui.startrecommend",
            b"ui.startaccount",
            b"privacy.consumer",
            b"privacy.tips",
            b"privacy.tips2",
            b"privacy.tips3",
            b"privacy.spotlightstart",
            b"privacy.welcome",
        ],
    ];
    GROUPS
        .iter()
        .position(|ids| ids.iter().any(|expected| exact_ascii(id, expected)))
        .map_or(-1, |index| index as i32)
}

fn observed(name: &[u16]) -> bool {
    const NAMES: &[&[u8]] = &[
        b"explorer",
        b"SearchHost",
        b"SearchApp",
        b"StartMenuExperienceHost",
        b"ShellExperienceHost",
        b"Widgets",
        b"WidgetService",
        b"RuntimeBroker",
        b"dwm",
    ];
    ascii_contains(name, b"CompatTelRunner")
        || NAMES.iter().any(|expected| ascii_equal(name, expected))
}

// op: 0 measured ID, 1 deferred reason, 2 ContainsObservedComponent, 3 observed process.
// All strings have explicit UTF-16 lengths; only the third (optional needle) may be null.
// Result -1 means invalid evidence, never permission to admit a candidate.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_candidate_query(
    op: u32,
    first: *const u16,
    first_len: u32,
    second: *const u16,
    second_len: u32,
    third: *const u16,
    third_len: u32,
) -> i32 {
    let limit = match op {
        0 | 1 => 256,
        2 => MAX_TEXT,
        3 => MAX_NAME,
        _ => return -1,
    };
    let Some(first) = text(first, first_len, limit) else {
        return -1;
    };
    match op {
        0 => i32::from(candidate_group(first) >= 0),
        1 => {
            let Some(components) = text(second, second_len, MAX_TEXT) else {
                return -1;
            };
            if exact_ascii(first, b"sys.gamedvr") || exact_ascii(first, b"sys.capture") {
                return 1;
            }
            match candidate_group(first) {
                -1 => 2,
                0 => 0, // Synthetic is admitted only AFTER the case-sensitive whitelist.
                1 => {
                    if ascii_contains(components, b"CompatTelRunner") {
                        0
                    } else {
                        3
                    }
                }
                2 => {
                    if ascii_contains(components, b"explorer") {
                        0
                    } else {
                        4
                    }
                }
                3 => {
                    if ascii_contains(components, b"SearchHost")
                        || ascii_contains(components, b"SearchApp")
                    {
                        0
                    } else {
                        5
                    }
                }
                4 => {
                    if ascii_contains(components, b"StartMenuExperienceHost")
                        || ascii_contains(components, b"ShellExperienceHost")
                    {
                        0
                    } else {
                        6
                    }
                }
                _ => 7,
            }
        }
        2 => {
            let Some(needle) = text(second, second_len, MAX_NAME) else {
                return -1;
            };
            let other = if third.is_null() {
                if third_len != 0 {
                    return -1;
                }
                None
            } else {
                let Some(value) = text(third, third_len, MAX_NAME) else {
                    return -1;
                };
                Some(value)
            };
            i32::from(
                ordinal_contains(first, needle)
                    || other.is_some_and(|n| ordinal_contains(first, n)),
            )
        }
        3 => i32::from(observed(first)),
        _ => -1,
    }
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
        if is_observed && cpu >= 0.05 {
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
            if !self.component_names.contains(&self.fold_scratch) {
                let added_units = name.len() + usize::from(!self.components.is_empty());
                if self.components.len() >= MAX_COMPONENTS
                    || self.component_units + added_units > MAX_TEXT
                {
                    return false;
                }
                if self.components.try_reserve(1).is_err()
                    || self.component_names.try_reserve(1).is_err()
                {
                    return false;
                }
                let (Some(original), Some(folded)) =
                    (copy_units(name), copy_units(&self.fold_scratch))
                else {
                    return false;
                };
                self.components.push(original); // Retain the first spelling in a case-insensitive group.
                self.component_names.insert(folded);
                self.component_units += added_units;
            }
        }
        if cpu.partial_cmp(&0.1).is_none_or(|order| order.is_lt())
            || is_observed
            || exact_ascii(name, b"Idle")
            || ascii_contains(name, b"Spanky")
        {
            return true;
        }
        if self.selected == 0 || cpu > self.first.cpu {
            std::mem::swap(&mut self.first, &mut self.second);
            if !self.first.assign(id, cpu, name) {
                return false;
            }
            self.selected = (self.selected + 1).min(2);
        } else if self.selected == 1 || cpu > self.second.cpu {
            if !self.second.assign(id, cpu, name) {
                return false;
            }
            self.selected = 2;
        }
        true
    }

    fn ordered(&self) -> (&ProcessItem, &ProcessItem) {
        if self.selected == 2 && self.first.id > self.second.id {
            (&self.second, &self.first)
        } else {
            (&self.first, &self.second)
        }
    }
}

fn copy_units(value: &[u16]) -> Option<Vec<u16>> {
    let mut result = Vec::new();
    result.try_reserve_exact(value.len()).ok()?;
    result.extend_from_slice(value);
    Some(result)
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

#[repr(C)]
pub struct CandidateSelection {
    cpu: f64,
    first_id: i32,
    second_id: i32,
    first_len: u32,
    second_len: u32,
    count: u32,
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_selection(
    handle: *mut CandidateAccumulator,
    output: *mut CandidateSelection,
) -> i32 {
    if output.is_null() || !output.is_aligned() {
        return 0;
    }
    *output = CandidateSelection {
        cpu: f64::NAN,
        first_id: 0,
        second_id: 0,
        first_len: 0,
        second_len: 0,
        count: 0,
    };
    let Some(state) = state(handle) else {
        return 0;
    };
    if !state.valid {
        return 0;
    }
    let (first, second) = state.ordered();
    *output = CandidateSelection {
        cpu: match state.selected {
            0 => 0.0,
            1 => state.first.cpu,
            _ => state.first.cpu + state.second.cpu,
        },
        first_id: if state.selected > 0 { first.id } else { 0 },
        second_id: if state.selected > 1 { second.id } else { 0 },
        first_len: if state.selected > 0 {
            first.name.len() as u32
        } else {
            0
        },
        second_len: if state.selected > 1 {
            second.name.len() as u32
        } else {
            0
        },
        count: state.selected,
    };
    1
}

// kind 0: Ordinal-sorted, pipe-joined components; kind 1: PID-ordered selected
// names concatenated, with lengths supplied by selection. No NUL terminator.
// Query with null/0, then copy under the same owner lock. Return 1 on success.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_accumulator_text(
    handle: *mut CandidateAccumulator,
    kind: u32,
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
    if !state.valid || kind > 1 {
        return 0;
    }
    let needed = if kind == 0 {
        state.component_units
    } else {
        usize::from(state.selected > 0) * state.first.name.len()
            + usize::from(state.selected > 1) * state.second.name.len()
    };
    *length = needed as u32;
    if output.is_null() {
        return i32::from(capacity == 0);
    }
    if !output.is_aligned() || (capacity as usize) < needed || capacity as usize > MAX_TEXT {
        return 0;
    }
    let target = std::slice::from_raw_parts_mut(output, needed);
    let mut offset = 0;
    if kind == 0 {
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
    } else {
        let (first, second) = state.ordered();
        for name in [&first.name, &second.name]
            .into_iter()
            .take(state.selected as usize)
        {
            target[offset..offset + name.len()].copy_from_slice(name);
            offset += name.len();
        }
    }
    1
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseProbeInput {
    updated_ticks: i64,
    now_ticks: i64,
    workload: i32,
    foreground_pid: i32,
    enabled: u8,
    present: u8,
    updated_kind: u8,
    now_kind: u8,
    game_active: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseSnapshot {
    observed_ticks: i64,
    window_handle: i64,
    round_trip_ms: f64,
    foreground_pid: i32,
    present: u8,
    round_trip_present: u8,
}

#[repr(C)]
#[derive(Clone, Copy)]
pub struct ForegroundResponseWindow {
    total_ms: f64,
    minimum_ms: f64,
    maximum_ms: f64,
    last_updated_ticks: i64,
    window_handle: i64,
    count: i32,
}

const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseProbeInput>()];
const _: [(); 32] = [(); std::mem::size_of::<ForegroundResponseSnapshot>()];
const _: [(); 48] = [(); std::mem::size_of::<ForegroundResponseWindow>()];

fn foreground_response_date(ticks: i64) -> bool {
    (0..=3_155_378_975_999_999_999).contains(&ticks)
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_can_probe(
    input: *const ForegroundResponseProbeInput,
    foreground: *const u16,
    foreground_length: u32,
) -> i32 {
    if input.is_null() || !input.is_aligned() {
        return -1;
    }
    let input = &*input;
    if input.enabled > 1 || input.present > 1 || input.game_active > 1 {
        return -1;
    }
    if input.enabled == 0 || input.workload != 3 {
        return 0;
    }
    let fresh = crate::ai_power::spanky_ai_power_status_fresh(
        input.present,
        input.updated_ticks,
        input.updated_kind,
        input.now_ticks,
        input.now_kind,
        200_000_000,
    );
    if fresh != 1 {
        return fresh;
    }
    if input.present == 0 || input.game_active != 0 || input.foreground_pid <= 0 {
        return 0;
    }
    let foreground = if foreground_length == 0 {
        &[]
    } else {
        let Some(value) = text(foreground, foreground_length, i32::MAX as usize) else {
            return -1;
        };
        value
    };
    let blank = foreground
        .iter()
        .all(|&c| char::from_u32(c as u32).is_some_and(crate::net_semantics::is_cs_whitespace));
    i32::from(!blank && !priority_indexer(foreground) && !priority_search_ui(foreground))
}

fn foreground_response_sample_abi(
    sample: &ForegroundResponseSnapshot,
    phase_since: i64,
    now: i64,
) -> bool {
    sample.present <= 1
        && sample.round_trip_present <= 1
        && foreground_response_date(sample.observed_ticks)
        && foreground_response_date(phase_since)
        && foreground_response_date(now)
}

fn foreground_response_recent(
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    sample.present == 1
        && expected_pid > 0
        && sample.foreground_pid == expected_pid
        && sample.observed_ticks > phase_since
        && sample.observed_ticks <= now
        && now - sample.observed_ticks <= 650_000_000
}

fn foreground_response_fresh(
    sample: &ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
) -> bool {
    foreground_response_recent(sample, expected_pid, phase_since, now)
        && sample.window_handle != 0
        && sample.round_trip_present == 1
        && sample.round_trip_ms.is_finite()
        && (0.0..=80.0).contains(&sample.round_trip_ms)
}

// Queries: FreshValid, NativeProbeFailedDuringTrial, WindowSwitched, display.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_sample(
    query: u32,
    sample: *const ForegroundResponseSnapshot,
    expected_pid: i32,
    expected_window_handle: i64,
    phase_since: i64,
    now: i64,
    reason: *const u16,
    reason_length: u32,
) -> i32 {
    if sample.is_null() || !sample.is_aligned() || query > 3 {
        return -1;
    }
    let sample = &*sample;
    if !foreground_response_sample_abi(sample, phase_since, now) {
        return -1;
    }
    match query {
        0 => i32::from(foreground_response_fresh(
            sample,
            expected_pid,
            phase_since,
            now,
        )),
        2 => i32::from(
            expected_window_handle != 0
                && foreground_response_fresh(sample, expected_pid, phase_since, now)
                && sample.window_handle != expected_window_handle,
        ),
        _ => {
            let eligible = if query == 1 {
                foreground_response_recent(sample, expected_pid, phase_since, now)
                    && sample.round_trip_present == 0
            } else {
                foreground_response_fresh(sample, expected_pid, 0, now)
            };
            if !eligible || reason_length == 0 || reason_length as usize > MAX_NAME {
                return 0;
            }
            let Some(reason) = text(reason, reason_length, MAX_NAME) else {
                return -1;
            };
            i32::from(if query == 1 {
                [
                    b"native-timeout-or-unavailable".as_slice(),
                    b"probe-unavailable",
                    b"foreground-switched-before-probe",
                    b"foreground-switched-after-probe",
                ]
                .iter()
                .any(|expected| exact_ascii(reason, expected))
            } else {
                exact_ascii(reason, b"WM_NULL-roundtrip")
            })
        }
    }
}

fn foreground_response_average(window: &ForegroundResponseWindow) -> f64 {
    if window.count > 0 {
        window.total_ms / window.count as f64
    } else {
        f64::NAN
    }
}

fn foreground_response_stable(window: &ForegroundResponseWindow) -> bool {
    let average = foreground_response_average(window);
    window.count >= 2
        && window.window_handle != 0
        && average.is_finite()
        && window.maximum_ms >= window.minimum_ms
        && window.maximum_ms - window.minimum_ms <= 12.0_f64.max(average * 1.5)
}

// Called only after both windows are stable and refer to the same HWND.
fn foreground_response_regressed(
    baseline: &ForegroundResponseWindow,
    candidate: &ForegroundResponseWindow,
) -> bool {
    let average = foreground_response_average(baseline);
    average >= 0.0 && foreground_response_average(candidate) > average + 15.0_f64.max(average * 2.0)
}

// Queries: StableWindow, SignificantRegression, ComparableAba. WM_NULL is only a proxy.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_windows(
    query: u32,
    baseline: *const ForegroundResponseWindow,
    candidate: *const ForegroundResponseWindow,
    restored: *const ForegroundResponseWindow,
) -> i32 {
    if baseline.is_null()
        || !baseline.is_aligned()
        || candidate.is_null()
        || !candidate.is_aligned()
        || restored.is_null()
        || !restored.is_aligned()
        || query > 2
    {
        return -1;
    }
    let (baseline, candidate, restored) = (&*baseline, &*candidate, &*restored);
    if !foreground_response_stable(baseline) {
        return 0;
    }
    if query == 0 {
        return 1;
    }
    if !foreground_response_stable(candidate) || baseline.window_handle != candidate.window_handle {
        return 0;
    }
    let average = foreground_response_average(baseline);
    i32::from(if query == 1 {
        foreground_response_regressed(baseline, candidate)
    } else {
        foreground_response_stable(restored)
            && baseline.window_handle == restored.window_handle
            && (foreground_response_average(restored) - average).abs()
                <= 10.0_f64.max(average * 0.5)
    })
}

// .NET Math.Min/Max propagate NaN and distinguish signed zero.
fn foreground_response_min(left: f64, right: f64) -> f64 {
    if left < right || left.is_nan() || (left == right && left.is_sign_negative()) {
        left
    } else {
        right
    }
}

fn foreground_response_max(left: f64, right: f64) -> f64 {
    if left > right || left.is_nan() || (left == right && !left.is_sign_negative()) {
        left
    } else {
        right
    }
}

#[no_mangle]
pub unsafe extern "C" fn spanky_ai_foreground_response_add(
    current: *const ForegroundResponseWindow,
    sample: *const ForegroundResponseSnapshot,
    expected_pid: i32,
    phase_since: i64,
    now: i64,
    output: *mut ForegroundResponseWindow,
) -> i32 {
    if current.is_null()
        || !current.is_aligned()
        || sample.is_null()
        || !sample.is_aligned()
        || output.is_null()
        || !output.is_aligned()
    {
        return -1;
    }
    let (current, sample) = (*current, *sample);
    if !foreground_response_sample_abi(&sample, phase_since, now)
        || !foreground_response_date(current.last_updated_ticks)
    {
        return -1;
    }
    if !foreground_response_fresh(&sample, expected_pid, phase_since, now)
        || sample.observed_ticks <= current.last_updated_ticks
        || (current.count > 0
            && (sample.window_handle != current.window_handle
                || sample.observed_ticks - current.last_updated_ticks > 1_000_000_000))
    {
        return 0;
    }
    *output = ForegroundResponseWindow {
        count: current.count.wrapping_add(1),
        total_ms: current.total_ms + sample.round_trip_ms,
        minimum_ms: if current.count == 0 {
            sample.round_trip_ms
        } else {
            foreground_response_min(current.minimum_ms, sample.round_trip_ms)
        },
        maximum_ms: if current.count == 0 {
            sample.round_trip_ms
        } else {
            foreground_response_max(current.maximum_ms, sample.round_trip_ms)
        },
        last_updated_ticks: sample.observed_ticks,
        window_handle: sample.window_handle,
    };
    1
}
