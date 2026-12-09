//! Candidate admission queries and evidence-reuse verdicts over UTF-16 strings.

use super::priority::priority_text;
use super::text::{ascii_contains, ascii_equal, exact_ascii, ordinal_equal, text};
use super::{MAX_NAME, MAX_TEXT};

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

// op: 0 measured ID, 1 deferred reason, 3 observed process.
// All strings have explicit UTF-16 lengths; only the second (optional components)
// may be null.
// Result -1 means invalid evidence, never permission to admit a candidate.
#[no_mangle]
pub unsafe extern "C" fn spanky_ai_candidate_query(
    op: u32,
    first: *const u16,
    first_len: u32,
    second: *const u16,
    second_len: u32,
) -> i32 {
    let limit = match op {
        0 | 1 => 256,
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
        3 => i32::from(observed(first)),
        _ => -1,
    }
}
