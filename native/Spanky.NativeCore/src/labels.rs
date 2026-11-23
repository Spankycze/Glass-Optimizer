//! Labels the state lists put on numbers: what a power-setting value or an
//! interrupt affinity policy is called in the row the user reads.
//!
//! Both rules are a short identifier and one integer, so they belong with the
//! data they name. Recomputing them in a second managed pass meant carrying a
//! rule table in the UI-facing service while the row already knew which setting
//! it came from. The identifiers compare ordinally, which is what the managed
//! `switch` over a string did.

/// Settings whose value is a percentage of the possible range.
const PERCENT: &[&str] = &[
    "cpu-min",
    "cpu-max",
    "core-park-min",
    "core-park-max",
    "core-park",
    "perf-inc-threshold",
    "perf-dec-threshold",
    "latency-unpark",
    "latency-perf",
    "idle-promote",
    "idle-demote",
];

/// One power-setting value as the state list shows it.
///
/// A `None` value is a setting the active plan does not carry, which is a
/// different answer than zero, so it is named before the identifier is read -
/// as the managed method did. `None` *result* is no verdict: an identifier this
/// table does not know. Today such an identifier prints a bare number, which is
/// also what the managed default answers, but refusing to guess keeps a setting
/// added on one side only from being labelled differently on the other.
pub fn power_value(id: &str, value: Option<i32>) -> Option<String> {
    let Some(value) = value else {
        return Some("Nedostupné".to_string());
    };
    let number = value.to_string();
    if PERCENT.contains(&id) {
        return Some(format!("{number} %"));
    }
    Some(
        match id {
            "boost" => match value {
                4 => "Efficient Aggressive",
                2 => "Aggressive",
                _ => return Some(format!("Hodnota {value}")),
            },
            "epp" | "latency-epp" | "epp-zero" => return Some(number),
            "cppc-autonomous" => {
                if value == 1 {
                    "Enabled"
                } else {
                    "Disabled"
                }
            }
            "perf-inc-policy" => match value {
                2 => "Rocket",
                0 => "Ideal",
                1 => "Single",
                _ => return Some(format!("Policy {value}")),
            },
            "perf-dec-policy" => match value {
                0 => "Ideal",
                2 => "Rocket",
                1 => "Single",
                _ => return Some(format!("Policy {value}")),
            },
            "perf-check" => return Some(format!("{number} ms")),
            "core-park-inc-policy" => {
                if value == 2 {
                    "All possible cores"
                } else {
                    return Some(format!("Policy {value}"));
                }
            }
            "core-park-dec-policy" => {
                if value == 0 {
                    "Ideal cores"
                } else {
                    return Some(format!("Policy {value}"));
                }
            }
            "core-park-inc-time" | "core-park-dec-time" => {
                return Some(format!("{number} interval"))
            }
            "duty-cycling" => {
                if value == 0 {
                    "Disabled"
                } else {
                    "Enabled"
                }
            }
            "cpu-idle" => {
                if value == 0 {
                    "Enabled"
                } else {
                    "Disabled"
                }
            }
            "cooling" => {
                if value == 1 {
                    "Active"
                } else {
                    "Passive"
                }
            }
            "aspm" => {
                if value == 0 {
                    "Off"
                } else {
                    "Power saving"
                }
            }
            "disk" | "display" | "sleep" | "hibernate" => {
                if value == 0 {
                    "Never"
                } else {
                    return Some(format!("{number} s"));
                }
            }
            "wake-timers" => match value {
                2 => "Important only",
                1 => "Enabled",
                _ => "Disabled",
            },
            "hybrid-sleep" | "away-mode" => {
                if value == 0 {
                    "Off"
                } else {
                    "On"
                }
            }
            "usb" => {
                if value == 0 {
                    "Disabled"
                } else {
                    "Enabled"
                }
            }
            "wifi" => {
                if value == 0 {
                    "Maximum Performance"
                } else {
                    return Some(format!("Power saving {value}"));
                }
            }
            "video-bias" => {
                if value == 1 {
                    "Performance"
                } else {
                    "Power saving"
                }
            }
            "video-mode" => match value {
                0 => "Optimize quality",
                1 => "Balanced",
                _ => "Power saving",
            },
            "boost-aggressive" => match value {
                2 => "Aggressive",
                4 => "Efficient Aggressive",
                _ => return Some(format!("Hodnota {value}")),
            },
            _ => return None,
        }
        .to_string(),
    )
}

/// One interrupt affinity policy as the interrupt list shows it. `None` is the
/// state Windows keeps when the device sets no policy at all. Out-of-range
/// policies keep the managed wording, which prints the number it was given.
pub fn interrupt_policy(policy: Option<i32>) -> String {
    let Some(policy) = policy else {
        return "Windows / driver default".to_string();
    };
    match policy {
        0 => "Machine default",
        1 => "All close processors",
        2 => "One close processor",
        3 => "All processors",
        4 => "Specified processors",
        5 => "Spread messages across processors",
        _ => return format!("Policy {policy}"),
    }
    .to_string()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn label(id: &str, value: Option<i32>) -> String {
        power_value(id, value).expect("the identifier is in the table")
    }

    #[test]
    fn missing_value_is_not_zero() {
        assert_eq!(label("cpu-min", None), "Nedostupné");
        assert_eq!(label("cpu-min", Some(0)), "0 %");
        // The missing answer is named before the identifier, so an unknown one
        // still reports the same text the managed null branch does.
        assert_eq!(label("whatever-else", None), "Nedostupné");
        assert_eq!(interrupt_policy(None), "Windows / driver default");
        assert_eq!(interrupt_policy(Some(0)), "Machine default");
    }

    #[test]
    fn percent_group_and_units() {
        assert_eq!(label("idle-promote", Some(7)), "7 %");
        assert_eq!(label("perf-check", Some(2_000)), "2000 ms");
        assert_eq!(label("core-park-dec-time", Some(10)), "10 interval");
        assert_eq!(label("disk", Some(0)), "Never");
        assert_eq!(label("sleep", Some(300)), "300 s");
        assert_eq!(label("hibernate", Some(0)), "Never");
    }

    #[test]
    fn policy_shapes_keep_their_own_digit_sets() {
        assert_eq!(label("perf-inc-policy", Some(2)), "Rocket");
        assert_eq!(label("perf-dec-policy", Some(2)), "Rocket");
        assert_eq!(label("perf-dec-policy", Some(0)), "Ideal");
        assert_eq!(label("perf-inc-policy", Some(9)), "Policy 9");
        assert_eq!(label("boost", Some(4)), "Efficient Aggressive");
        assert_eq!(label("boost", Some(7)), "Hodnota 7");
        assert_eq!(label("boost-aggressive", Some(4)), "Efficient Aggressive");
        assert_eq!(label("boost-aggressive", Some(2)), "Aggressive");
        assert_eq!(label("core-park-inc-policy", Some(2)), "All possible cores");
        assert_eq!(label("core-park-dec-policy", Some(0)), "Ideal cores");
        assert_eq!(label("core-park-dec-policy", Some(2)), "Policy 2");
        assert_eq!(label("wifi", Some(0)), "Maximum Performance");
        assert_eq!(label("wifi", Some(1)), "Power saving 1");
        assert_eq!(label("wake-timers", Some(2)), "Important only");
        assert_eq!(label("wake-timers", Some(0)), "Disabled");
        assert_eq!(label("hybrid-sleep", Some(1)), "On");
        assert_eq!(label("away-mode", Some(0)), "Off");
        assert_eq!(label("usb", Some(1)), "Enabled");
        assert_eq!(label("video-bias", Some(1)), "Performance");
        assert_eq!(label("video-mode", Some(1)), "Balanced");
        assert_eq!(label("video-mode", Some(7)), "Power saving");
        assert_eq!(label("cooling", Some(1)), "Active");
        assert_eq!(label("aspm", Some(1)), "Power saving");
        assert_eq!(label("duty-cycling", Some(1)), "Enabled");
        assert_eq!(label("cpu-idle", Some(1)), "Disabled");
        assert_eq!(label("cppc-autonomous", Some(1)), "Enabled");
        assert_eq!(label("epp", Some(6)), "6");
        assert_eq!(label("latency-epp", Some(6)), "6");
        assert_eq!(label("epp-zero", Some(6)), "6");
    }

    #[test]
    fn identifiers_compare_ordinally_and_unknown_ones_answer_nothing() {
        // The managed switch was ordinal, so a different casing or a stray space
        // is a different identifier - and an identifier the table does not know
        // is no verdict rather than a guess about how it should read.
        assert_eq!(power_value("CPU-MIN", Some(20)), None);
        assert_eq!(power_value("cpu-min ", Some(20)), None);
        assert_eq!(power_value("", Some(-1)), None);
        assert_eq!(power_value("display", Some(0)), Some("Never".to_string()));
        assert_eq!(power_value("DISPLAY", Some(0)), None);
    }

    #[test]
    fn extremes_print_the_signed_digits() {
        assert_eq!(label("epp", Some(i32::MIN)), "-2147483648");
        assert_eq!(label("cpu-max", Some(i32::MAX)), "2147483647 %");
        assert_eq!(interrupt_policy(Some(6)), "Policy 6");
        assert_eq!(interrupt_policy(Some(i32::MIN)), "Policy -2147483648");
    }
}
