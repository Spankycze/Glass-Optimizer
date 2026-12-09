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
    if PERCENT.contains(&id) {
        return Some(format!("{value} %"));
    }
    let handler = POWER_LABEL_RULES
        .iter()
        .find_map(|(ids, handler)| ids.contains(&id).then_some(*handler))?;
    Some(handler(value))
}

/// Identifiers whose value is printed as it stands.
const PLAIN_NUMBER: &[&str] = &["epp", "latency-epp", "epp-zero"];
const MILLISECONDS: &[&str] = &["perf-check"];
const INTERVAL: &[&str] = &["core-park-inc-time", "core-park-dec-time"];
const BOOST_LABELS: &[&str] = &["boost", "boost-aggressive"];
const POLICY_LABELS: &[&str] = &["perf-inc-policy", "perf-dec-policy"];
const CORE_PARK_INC_LABELS: &[&str] = &["core-park-inc-policy"];
const CORE_PARK_DEC_LABELS: &[&str] = &["core-park-dec-policy"];
const ENABLED_WHEN_NONZERO: &[&str] = &["duty-cycling", "usb"];
const ENABLED_WHEN_ZERO: &[&str] = &["cpu-idle"];
const ON_WHEN_NONZERO: &[&str] = &["hybrid-sleep", "away-mode"];
const ACTIVE_WHEN_ONE: &[&str] = &["cooling"];
const ASPM_LABELS: &[&str] = &["aspm"];
const NEVER_OR_SECONDS: &[&str] = &["disk", "display", "sleep", "hibernate"];
const WAKE_TIMER_LABELS: &[&str] = &["wake-timers"];
const WIFI_LABELS: &[&str] = &["wifi"];
const VIDEO_BIAS_LABELS: &[&str] = &["video-bias"];
const VIDEO_MODE_LABELS: &[&str] = &["video-mode"];
const AUTONOMOUS_LABELS: &[&str] = &["cppc-autonomous"];

/// One label per identifier group, in the order the managed switch listed them.
type LabelRule = fn(i32) -> String;

const POWER_LABEL_RULES: &[(&[&str], LabelRule)] = &[
    (PLAIN_NUMBER, plain_number),
    (BOOST_LABELS, boost_label),
    (POLICY_LABELS, policy_label),
    (MILLISECONDS, milliseconds),
    (CORE_PARK_INC_LABELS, core_park_inc_label),
    (CORE_PARK_DEC_LABELS, core_park_dec_label),
    (INTERVAL, interval),
    (ENABLED_WHEN_NONZERO, enabled_when_nonzero),
    (ENABLED_WHEN_ZERO, disabled_when_nonzero),
    (ACTIVE_WHEN_ONE, active_when_one),
    (ASPM_LABELS, aspm_label),
    (NEVER_OR_SECONDS, never_or_seconds),
    (WAKE_TIMER_LABELS, wake_timer_label),
    (ON_WHEN_NONZERO, on_when_nonzero),
    (WIFI_LABELS, wifi_label),
    (VIDEO_BIAS_LABELS, video_bias_label),
    (VIDEO_MODE_LABELS, video_mode_label),
    (AUTONOMOUS_LABELS, autonomous_label),
];

fn plain_number(value: i32) -> String {
    value.to_string()
}

fn milliseconds(value: i32) -> String {
    format!("{value} ms")
}

fn interval(value: i32) -> String {
    format!("{value} interval")
}

fn boost_label(value: i32) -> String {
    match value {
        4 => "Efficient Aggressive".to_string(),
        2 => "Aggressive".to_string(),
        _ => format!("Hodnota {value}"),
    }
}

fn policy_label(value: i32) -> String {
    match value {
        2 => "Rocket".to_string(),
        0 => "Ideal".to_string(),
        1 => "Single".to_string(),
        _ => format!("Policy {value}"),
    }
}

fn core_park_inc_label(value: i32) -> String {
    if value == 2 {
        "All possible cores".to_string()
    } else {
        format!("Policy {value}")
    }
}

fn core_park_dec_label(value: i32) -> String {
    if value == 0 {
        "Ideal cores".to_string()
    } else {
        format!("Policy {value}")
    }
}

fn enabled_when_nonzero(value: i32) -> String {
    if value == 0 {
        "Disabled".to_string()
    } else {
        "Enabled".to_string()
    }
}

fn disabled_when_nonzero(value: i32) -> String {
    if value == 0 {
        "Enabled".to_string()
    } else {
        "Disabled".to_string()
    }
}

fn active_when_one(value: i32) -> String {
    if value == 1 {
        "Active".to_string()
    } else {
        "Passive".to_string()
    }
}

fn aspm_label(value: i32) -> String {
    if value == 0 {
        "Off".to_string()
    } else {
        "Power saving".to_string()
    }
}

fn never_or_seconds(value: i32) -> String {
    if value == 0 {
        "Never".to_string()
    } else {
        format!("{value} s")
    }
}

fn wake_timer_label(value: i32) -> String {
    match value {
        2 => "Important only".to_string(),
        1 => "Enabled".to_string(),
        _ => "Disabled".to_string(),
    }
}

fn on_when_nonzero(value: i32) -> String {
    if value == 0 {
        "Off".to_string()
    } else {
        "On".to_string()
    }
}

fn wifi_label(value: i32) -> String {
    if value == 0 {
        "Maximum Performance".to_string()
    } else {
        format!("Power saving {value}")
    }
}

fn video_bias_label(value: i32) -> String {
    if value == 1 {
        "Performance".to_string()
    } else {
        "Power saving".to_string()
    }
}

fn video_mode_label(value: i32) -> String {
    match value {
        0 => "Optimize quality".to_string(),
        1 => "Balanced".to_string(),
        _ => "Power saving".to_string(),
    }
}

fn autonomous_label(value: i32) -> String {
    if value == 1 {
        "Enabled".to_string()
    } else {
        "Disabled".to_string()
    }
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
    fn every_rule_group_answers_its_own_labels() {
        assert_eq!(label("epp", Some(-2)), "-2");
        assert_eq!(label("perf-check", Some(0)), "0 ms");
        assert_eq!(label("core-park-inc-time", Some(0)), "0 interval");
        assert_eq!(label("display", Some(0)), "Never");
        assert_eq!(label("hibernate", Some(1)), "1 s");
        assert_eq!(label("usb", Some(0)), "Disabled");
        assert_eq!(label("cpu-idle", Some(0)), "Enabled");
        assert_eq!(label("hybrid-sleep", Some(0)), "Off");
        assert_eq!(label("cooling", Some(0)), "Passive");
        assert_eq!(label("aspm", Some(0)), "Off");
        assert_eq!(label("boost-aggressive", Some(9)), "Hodnota 9");
        assert_eq!(label("perf-dec-policy", Some(1)), "Single");
        assert_eq!(label("core-park-inc-policy", Some(0)), "Policy 0");
        assert_eq!(label("video-bias", Some(0)), "Power saving");
        assert_eq!(label("video-mode", Some(0)), "Optimize quality");
        assert_eq!(label("cppc-autonomous", Some(0)), "Disabled");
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
