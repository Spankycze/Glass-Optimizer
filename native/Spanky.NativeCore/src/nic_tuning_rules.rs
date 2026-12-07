use crate::read_bounded_utf16_units;

const MAX_TEXT_UNITS: usize = 16_384;

const LINK_MISSING_PROPERTY: i32 = -1;
const LINK_NO_ROW: i32 = -2;
const LINK_QUERY_REJECTED: i32 = -3;

const STATE_SUPPORTED: u8 = 0;
const STATE_UNSUPPORTED: u8 = 1;
const STATE_ERROR: u8 = 2;

const SELECTIVE_UNSUPPORTED: u8 = 0;
const SELECTIVE_DISABLED: u8 = 1;
const SELECTIVE_ENABLED: u8 = 2;
const SELECTIVE_ERROR: u8 = 3;

const READBACK_TARGETS: &[&str] = &[
    "Energy-Efficient Ethernet",
    "Energy Efficient Ethernet",
    "EEE",
    "Advanced EEE",
    "Green Ethernet",
    "Green Ethernet Lite",
    "Power Saving Mode",
    "System Idle Power Saver",
    "Ultra Low Power Mode",
    "Gigabit Lite",
    "Auto Disable Gigabit",
    "Receive Side Scaling",
    "RSS",
    "Reduce Speed On Power Down",
    "Interrupt Moderation",
    "Flow Control",
    "Packet Coalescing",
    "Large Send Offload v2 (IPv4)",
    "Large Send Offload v2 (IPv6)",
    "Receive Buffers",
    "Transmit Buffers",
];

const ENABLED_PRIORITY: &[&str] = &[
    "Rx & Tx Enabled",
    "Enabled",
    "On",
    "Yes",
    "Rx Enabled",
    "Tx Enabled",
];

const DISABLED_PRIORITY: &[&str] = &["Disabled", "Off", "No"];

#[repr(C)]
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct NicLinkClassification {
    pub rss_state: u8,
    pub rss_enabled: u8,
    pub rsc_state: u8,
    pub rsc_ipv4_enabled: u8,
    pub rsc_ipv6_enabled: u8,
    pub selective_suspend_state: u8,
    pub selective_suspend_value: u8,
    pub _reserved: u8,
}

fn decode_green_ethernet_str(raw: &str) -> i32 {
    match raw {
        "0" => 0,
        "1" => 1,
        _ => -1,
    }
}

fn is_readback_target_str(name: &str) -> bool {
    READBACK_TARGETS
        .iter()
        .any(|target| target.eq_ignore_ascii_case(name))
}

fn select_toggle_target_index(values: &[&str], enabled: bool) -> i32 {
    let priorities = if enabled {
        ENABLED_PRIORITY
    } else {
        DISABLED_PRIORITY
    };
    for wanted in priorities {
        if let Some((idx, _)) = values
            .iter()
            .enumerate()
            .find(|(_, candidate)| candidate.eq_ignore_ascii_case(wanted))
        {
            return idx as i32;
        }
    }
    -1
}

fn select_green_ethernet_disabled_idx(display_values: &[&str], registry_values: &[&str]) -> i32 {
    if display_values.is_empty() || display_values.len() != registry_values.len() {
        return -2;
    }
    let mut matched: Option<usize> = None;
    for (idx, reg) in registry_values.iter().enumerate() {
        if *reg != "0" {
            continue;
        }
        if matched.is_some() {
            return -3;
        }
        matched = Some(idx);
    }
    match matched {
        Some(idx) if !display_values[idx].trim().is_empty() => idx as i32,
        _ => -4,
    }
}

fn classify_link_states(
    rss_code: i32,
    rsc_ipv4_code: i32,
    rsc_ipv6_code: i32,
    selective_code: i32,
) -> NicLinkClassification {
    let (rss_state, rss_enabled) = match rss_code {
        1 => (STATE_SUPPORTED, 1),
        0 | LINK_MISSING_PROPERTY => (STATE_SUPPORTED, 0),
        LINK_NO_ROW => (STATE_UNSUPPORTED, 0),
        _ => (STATE_ERROR, 0),
    };

    let (rsc_state, rsc_ipv4_enabled, rsc_ipv6_enabled) =
        if rsc_ipv4_code == LINK_QUERY_REJECTED || rsc_ipv6_code == LINK_QUERY_REJECTED {
            (STATE_ERROR, 0, 0)
        } else if rsc_ipv4_code == LINK_NO_ROW && rsc_ipv6_code == LINK_NO_ROW {
            (STATE_UNSUPPORTED, 0, 0)
        } else {
            (
                STATE_SUPPORTED,
                u8::from(rsc_ipv4_code == 1),
                u8::from(rsc_ipv6_code == 1),
            )
        };

    let (selective_suspend_state, selective_suspend_value) = match selective_code {
        LINK_QUERY_REJECTED => (STATE_ERROR, SELECTIVE_ERROR),
        1 => (STATE_SUPPORTED, SELECTIVE_DISABLED),
        2 => (STATE_SUPPORTED, SELECTIVE_ENABLED),
        _ => (STATE_UNSUPPORTED, SELECTIVE_UNSUPPORTED),
    };

    NicLinkClassification {
        rss_state,
        rss_enabled,
        rsc_state,
        rsc_ipv4_enabled,
        rsc_ipv6_enabled,
        selective_suspend_state,
        selective_suspend_value,
        _reserved: 0,
    }
}

/// Decodes raw `EnableGreenEthernet` registry value (`"0"` -> `0`, `"1"` -> `1`, otherwise `-1`).
///
/// # Safety
/// `raw` must be null or a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_nic_decode_green_ethernet_value(raw: *const u16) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(raw, 64) else {
            return -1;
        };
        let text = String::from_utf16_lossy(&units);
        decode_green_ethernet_str(&text)
    })
    .unwrap_or(-1)
}

/// Checks whether a NIC advanced property display name belongs to the readback target set.
/// Returns `1` if matched, `0` if not, `-1` on null/invalid input.
///
/// # Safety
/// `display_name` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_nic_is_readback_target(display_name: *const u16) -> i32 {
    std::panic::catch_unwind(|| {
        let Some(units) = read_bounded_utf16_units(display_name, 512) else {
            return -1;
        };
        let text = String::from_utf16_lossy(&units);
        i32::from(is_readback_target_str(&text))
    })
    .unwrap_or(-1)
}

/// Selects the highest-priority toggle target index from `\n`-delimited `valid_values_nl`.
/// Returns 0-based index `>= 0` on match, `-1` when no option matches, `-2` on invalid arguments.
///
/// # Safety
/// `valid_values_nl` must be a valid NUL-terminated UTF-16 string.
#[no_mangle]
pub unsafe extern "C" fn spanky_nic_select_toggle_target(
    valid_values_nl: *const u16,
    enabled: u8,
) -> i32 {
    std::panic::catch_unwind(|| {
        if enabled > 1 {
            return -2;
        }
        let Some(units) = read_bounded_utf16_units(valid_values_nl, MAX_TEXT_UNITS) else {
            return -2;
        };
        if units.is_empty() {
            return -1;
        }
        let text = String::from_utf16_lossy(&units);
        let values: Vec<&str> = text.split('\n').collect();
        select_toggle_target_index(&values, enabled != 0)
    })
    .unwrap_or(-2)
}

/// Resolves the unique disabled (`"0"`) display-value index from parallel `\n`-delimited lists.
/// Returns `>= 0` index on unique match, `-2` on empty/mismatched lists, `-3` on duplicate `"0"`,
/// `-4` when `"0"` is missing or maps to an empty/whitespace display value.
///
/// # Safety
/// `display_values_nl` and `registry_values_nl` must be valid NUL-terminated UTF-16 strings.
#[no_mangle]
pub unsafe extern "C" fn spanky_nic_select_green_ethernet_disabled_index(
    display_values_nl: *const u16,
    registry_values_nl: *const u16,
    count: u32,
) -> i32 {
    std::panic::catch_unwind(|| {
        if count == 0 {
            return -2;
        }
        let (Some(disp_units), Some(reg_units)) = (
            read_bounded_utf16_units(display_values_nl, MAX_TEXT_UNITS),
            read_bounded_utf16_units(registry_values_nl, MAX_TEXT_UNITS),
        ) else {
            return -2;
        };
        let disp_text = String::from_utf16_lossy(&disp_units);
        let reg_text = String::from_utf16_lossy(&reg_units);
        let disp_items: Vec<&str> = disp_text.split('\n').collect();
        let reg_items: Vec<&str> = reg_text.split('\n').collect();
        if disp_items.len() != count as usize || reg_items.len() != count as usize {
            return -2;
        }
        select_green_ethernet_disabled_idx(&disp_items, &reg_items)
    })
    .unwrap_or(-2)
}

/// Classifies raw native RSS, RSC (IPv4/IPv6), and Selective Suspend codes into provider states.
/// Returns `1` on success, `-1` on null output pointer.
///
/// # Safety
/// `out_class` must be a valid writable pointer.
#[no_mangle]
pub unsafe extern "C" fn spanky_nic_classify_link_states(
    rss_code: i32,
    rsc_ipv4_code: i32,
    rsc_ipv6_code: i32,
    selective_code: i32,
    out_class: *mut NicLinkClassification,
) -> i32 {
    std::panic::catch_unwind(|| {
        if out_class.is_null() {
            return -1;
        }
        *out_class = classify_link_states(rss_code, rsc_ipv4_code, rsc_ipv6_code, selective_code);
        1
    })
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wide_nul(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    #[test]
    fn struct_layout_and_green_ethernet_decoding_are_exact() {
        assert_eq!(std::mem::size_of::<NicLinkClassification>(), 8);
        assert_eq!(
            unsafe { spanky_nic_decode_green_ethernet_value(wide_nul("0").as_ptr()) },
            0
        );
        assert_eq!(
            unsafe { spanky_nic_decode_green_ethernet_value(wide_nul("1").as_ptr()) },
            1
        );
        assert_eq!(
            unsafe { spanky_nic_decode_green_ethernet_value(wide_nul("2").as_ptr()) },
            -1
        );
        assert_eq!(
            unsafe { spanky_nic_decode_green_ethernet_value(std::ptr::null()) },
            -1
        );
    }

    #[test]
    fn toggle_target_selection_respects_priority_order() {
        let vals = wide_nul("Tx Enabled\nEnabled\nRx & Tx Enabled\nDisabled");
        assert_eq!(
            unsafe { spanky_nic_select_toggle_target(vals.as_ptr(), 1) },
            2
        );
        assert_eq!(
            unsafe { spanky_nic_select_toggle_target(vals.as_ptr(), 0) },
            3
        );
        assert_eq!(
            unsafe { spanky_nic_select_toggle_target(vals.as_ptr(), 2) },
            -2
        );
        assert_eq!(
            unsafe { spanky_nic_select_toggle_target(std::ptr::null(), 1) },
            -2
        );
    }

    #[test]
    fn green_ethernet_disabled_selection_handles_localized_and_ambiguous_lists() {
        let disp = wide_nul("Zakázáno\nPovoleno");
        let reg = wide_nul("0\n1");
        assert_eq!(
            unsafe {
                spanky_nic_select_green_ethernet_disabled_index(disp.as_ptr(), reg.as_ptr(), 2)
            },
            0
        );

        let dup_reg = wide_nul("0\n0");
        assert_eq!(
            unsafe {
                spanky_nic_select_green_ethernet_disabled_index(disp.as_ptr(), dup_reg.as_ptr(), 2)
            },
            -3
        );

        let missing_zero = wide_nul("1\n2");
        assert_eq!(
            unsafe {
                spanky_nic_select_green_ethernet_disabled_index(
                    disp.as_ptr(),
                    missing_zero.as_ptr(),
                    2,
                )
            },
            -4
        );

        let blank_disp = wide_nul("   \nPovoleno");
        assert_eq!(
            unsafe {
                spanky_nic_select_green_ethernet_disabled_index(
                    blank_disp.as_ptr(),
                    reg.as_ptr(),
                    2,
                )
            },
            -4
        );

        assert_eq!(
            unsafe {
                spanky_nic_select_green_ethernet_disabled_index(disp.as_ptr(), reg.as_ptr(), 0)
            },
            -2
        );
    }

    #[test]
    fn link_state_classification_matches_provider_semantics() {
        let mut out = NicLinkClassification::default();
        assert_eq!(
            unsafe { spanky_nic_classify_link_states(1, 1, 0, 2, &mut out) },
            1
        );
        assert_eq!(out.rss_state, STATE_SUPPORTED);
        assert_eq!(out.rss_enabled, 1);
        assert_eq!(out.rsc_state, STATE_SUPPORTED);
        assert_eq!(out.rsc_ipv4_enabled, 1);
        assert_eq!(out.rsc_ipv6_enabled, 0);
        assert_eq!(out.selective_suspend_state, STATE_SUPPORTED);
        assert_eq!(out.selective_suspend_value, SELECTIVE_ENABLED);

        assert_eq!(
            unsafe {
                spanky_nic_classify_link_states(
                    LINK_NO_ROW,
                    LINK_QUERY_REJECTED,
                    0,
                    LINK_QUERY_REJECTED,
                    &mut out,
                )
            },
            1
        );
        assert_eq!(out.rss_state, STATE_UNSUPPORTED);
        assert_eq!(out.rsc_state, STATE_ERROR);
        assert_eq!(out.selective_suspend_state, STATE_ERROR);
        assert_eq!(out.selective_suspend_value, SELECTIVE_ERROR);

        assert_eq!(
            unsafe { spanky_nic_classify_link_states(0, 0, 0, 0, std::ptr::null_mut()) },
            -1
        );
    }

    #[test]
    fn readback_target_matches_case_insensitively() {
        assert_eq!(
            unsafe { spanky_nic_is_readback_target(wide_nul("green ethernet").as_ptr()) },
            1
        );
        assert_eq!(
            unsafe { spanky_nic_is_readback_target(wide_nul("Unknown Property").as_ptr()) },
            0
        );
        assert_eq!(
            unsafe { spanky_nic_is_readback_target(std::ptr::null()) },
            -1
        );
    }
}
