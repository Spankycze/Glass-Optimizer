use super::*;

impl AiWorkloadClass {
    pub(super) const fn key(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Background => "Background",
            Self::Interactive => "Interactive",
            Self::Game => "Game",
        }
    }

    pub(super) fn from_code(code: i32) -> Self {
        match code {
            0 => Self::Unknown,
            1 => Self::Idle,
            2 => Self::Background,
            3 => Self::Interactive,
            4 => Self::Game,
            _ => Self::Unknown,
        }
    }
}

pub(super) static NATIVE_VERDICT_FAILURES: OnceLock<Mutex<HashSet<&'static str>>> = OnceLock::new();

/// Původní `require_native` panikoval, jenže po panicu se AI smyčka už nerestartuje
/// (`restart_requested` zůstane false) a úklid pak selže — jeden cizí verdikt
/// tudíž umlčí celou vrstvu. Neočekávaná hodnota proto tick jen vynechá;
/// hláší se jednou za operaci, aby trvalý version skew nezaplavil deník.
pub(super) fn native_or_none<T>(result: io::Result<T>, operation: &'static str) -> Option<T> {
    match result {
        Ok(value) => Some(value),
        Err(error) => {
            let reported = NATIVE_VERDICT_FAILURES
                .get_or_init(|| Mutex::new(HashSet::new()))
                .lock()
                .is_ok_and(|mut seen| seen.insert(operation));
            if reported {
                logging::error(
                    "hardware",
                    format!("AI_SMART_NATIVE_VERDICT_FAILED {operation}: {error}"),
                    None,
                );
            }
            None
        }
    }
}

pub(super) fn smart_baseline_eq(left: SmartBaseline, right: SmartBaseline) -> bool {
    pub(super) fn number_eq(left: f64, right: f64) -> bool {
        left == right || (left.is_nan() && right.is_nan())
    }

    number_eq(left.temp, right.temp)
        && number_eq(left.power, right.power)
        && number_eq(left.load, right.load)
        && number_eq(left.rpm, right.rpm)
        && number_eq(left.clock, right.clock)
        && left.updated == right.updated
        && left.samples == right.samples
}

pub(super) fn phase_text(code: i32) -> &'static str {
    match code {
        0 => "None",
        1 => "Loading/Heavy",
        2 => "Gameplay",
        3 => "Menu/AFK",
        4 => "Light",
        5 => "Detected",
        _ => "None",
    }
}

pub(super) fn mode_text(code: i32) -> &'static str {
    match code {
        0 => "OFF",
        1 => "SensorFallback",
        2 => "Performance",
        3 => "Idle",
        4 => "Watch",
        5 => "BackgroundEfficient",
        6 => "Adaptive",
        _ => "OFF",
    }
}

pub(super) fn direction_text(code: i32) -> &'static str {
    match code {
        0 => "teplota je stabilní",
        1 => "teplota rychle roste",
        2 => "teplota roste",
        3 => "teplota klesá",
        _ => "teplota je stabilní",
    }
}

pub(super) fn build_prediction(
    native: &NativeCore,
    result: &SmartOutput,
    game_phase: &str,
    numbers: &CurrentCultureNumbers,
) -> String {
    let direction = direction_text(
        native_or_none(
            native.smart_direction(result.trend),
            "Smart trend direction",
        )
        .unwrap_or(0),
    );
    let mut text = if result.temperature_available == 0 {
        format!(
            "CPU teplota nedostupná • modelový odhad {} °C → 10 s {}",
            numbers.format(result.temp, 1),
            numbers.format(result.predicted, 1)
        )
    } else {
        format!(
            "{direction} • teď {} °C → 10 s {}",
            numbers.format(result.temp, 1),
            numbers.format(result.predicted, 1)
        )
    };
    let _ = write!(text, " °C • {} W • ", numbers.format(result.power, 0));
    if result.bias > 0 {
        let _ = write!(
            text,
            "předstih +{} RPM",
            numbers.format(f64::from(result.bias), 0)
        );
    } else if result.bias < 0 {
        let _ = write!(
            text,
            "zklidnění {} RPM",
            numbers.format(f64::from(result.bias), 0)
        );
    } else {
        text.push_str("bez korekce RPM");
    }
    let _ = write!(
        text,
        " • anomaly {} • confidence {}%",
        numbers.format(result.anomaly, 0),
        numbers.format(result.confidence, 0)
    );
    if game_phase != "None" {
        text.push_str(" • ");
        text.push_str(game_phase);
    }
    text
}
