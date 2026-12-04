//! Produkční parity `AiSmartRuntimeService`: model, stav a rozhodování zůstávají
//! v nativním C ABI, tento modul vlastní jen řízení ticku, texty a atomický JSON.

use std::collections::HashSet;
use std::fs::File;
use std::io::{self, Read};
use std::sync::{Arc, Mutex, OnceLock};

use serde::de::{self, MapAccess, Visitor};
use serde::ser::SerializeMap;
use serde::{Deserialize, Deserializer, Serialize, Serializer};
use windows::core::{PCWSTR, PWSTR};
use windows::Win32::Foundation::FILETIME;
use windows::Win32::Globalization::{
    GetLocaleInfoEx, GetNumberFormatEx, LOCALE_INEGNUMBER, LOCALE_SDECIMAL, LOCALE_SNAN,
    LOCALE_SNEGINFINITY, LOCALE_SPOSINFINITY, LOCALE_STHOUSAND, NUMBERFMTW,
};
use windows::Win32::Storage::FileSystem::{FileTimeToLocalFileTime, LocalFileTimeToFileTime};

use crate::atomic_file::write_text_atomic;
use crate::lianli_hid::MAXIMUM_RPM;
use crate::logging;
use crate::native::{
    AiWorkloadClass, NativeCore, SmartBaseline, SmartInput, SmartOutput, SmartState,
};
use crate::paths;
use crate::telemetry::CpuTelemetrySample;
use crate::time::DotNetDateTime;

const MAX_MODEL_BYTES: u64 = 1024 * 1024;
const TICKS_AT_UNIX_EPOCH: i64 = 621_355_968_000_000_000;
const TICKS_PER_SECOND: i64 = 10_000_000;
const ACTION_TEXTS: [&str; 11] = [
    "none",
    "HID reconnect/watch",
    "CPU telemetry fallback",
    "fan feedback unavailable",
    "fan target self-heal",
    "thermal anomaly protection",
    "HID telemetry restored",
    "CPU telemetry restored",
    "fan feedback restored",
    "predictive fan preboost",
    "game load preboost",
];

/// Formátování `0` a `0.0` přes Windows NLS zachovává i .NET midpoint rounding.
struct CurrentCultureNumbers {
    decimal_separator: Vec<u16>,
    thousand_separator: Vec<u16>,
    negative_order: u32,
    nan: String,
    positive_infinity: String,
    negative_infinity: String,
}

impl CurrentCultureNumbers {
    fn new() -> Self {
        let decimal_separator = locale_text(LOCALE_SDECIMAL);
        let thousand_separator = locale_text(LOCALE_STHOUSAND);
        let negative_order = locale_text(LOCALE_INEGNUMBER);
        let negative_order = String::from_utf16(&negative_order[..negative_order.len() - 1])
            .expect("Windows negative number order is UTF-16")
            .parse()
            .expect("Windows negative number order is numeric");
        Self {
            decimal_separator,
            thousand_separator,
            negative_order,
            nan: locale_string(LOCALE_SNAN),
            positive_infinity: locale_string(LOCALE_SPOSINFINITY),
            negative_infinity: locale_string(LOCALE_SNEGINFINITY),
        }
    }

    fn format(&self, value: f64, digits: u32) -> String {
        if value.is_nan() {
            return self.nan.clone();
        }
        if value == f64::INFINITY {
            return self.positive_infinity.clone();
        }
        if value == f64::NEG_INFINITY {
            return self.negative_infinity.clone();
        }

        let value: Vec<u16> = value.to_string().encode_utf16().chain(Some(0)).collect();
        let format = NUMBERFMTW {
            NumDigits: digits,
            LeadingZero: 1,
            Grouping: 0,
            lpDecimalSep: PWSTR(self.decimal_separator.as_ptr().cast_mut()),
            lpThousandSep: PWSTR(self.thousand_separator.as_ptr().cast_mut()),
            NegativeOrder: self.negative_order,
        };
        // SAFETY: Všechny UTF-16 buffery jsou nulou ukončené a žijí po celé volání;
        // NLS separátory pouze čte a NULL locale znamená aktuálního Windows uživatele.
        let required = unsafe {
            GetNumberFormatEx(
                PCWSTR::null(),
                0,
                PCWSTR(value.as_ptr()),
                Some(&format),
                None,
            )
        };
        assert!(required > 0, "Windows number format size query failed");
        let mut output = vec![0_u16; required as usize];
        // SAFETY: Výstupní buffer má právě vrácenou kapacitu včetně ukončovací nuly.
        let written = unsafe {
            GetNumberFormatEx(
                PCWSTR::null(),
                0,
                PCWSTR(value.as_ptr()),
                Some(&format),
                Some(&mut output),
            )
        };
        assert!(
            written > 0 && written as usize <= output.len(),
            "Windows number format failed"
        );
        String::from_utf16(&output[..written as usize - 1])
            .expect("Windows number format is UTF-16")
    }
}

fn locale_text(kind: u32) -> Vec<u16> {
    // SAFETY: NULL locale vybírá výchozí lokalitu uživatele a NULL buffer jen zjišťuje délku.
    let required = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, None) };
    assert!(required > 0, "Windows locale text size query failed");
    let mut output = vec![0_u16; required as usize];
    // SAFETY: Buffer má vrácenou kapacitu včetně ukončovací nuly.
    let written = unsafe { GetLocaleInfoEx(PCWSTR::null(), kind, Some(&mut output)) };
    assert!(
        written > 0 && written as usize <= output.len(),
        "Windows locale text query failed"
    );
    output.truncate(written as usize);
    output
}

fn locale_string(kind: u32) -> String {
    let value = locale_text(kind);
    String::from_utf16(&value[..value.len() - 1]).expect("Windows locale text is UTF-16")
}

impl AiWorkloadClass {
    const fn key(self) -> &'static str {
        match self {
            Self::Unknown => "Unknown",
            Self::Idle => "Idle",
            Self::Background => "Background",
            Self::Interactive => "Interactive",
            Self::Game => "Game",
        }
    }

    fn from_code(code: i32) -> Self {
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

/// Veřejný výsledek jednoho ticku, odpovídající C# recordu.
#[derive(Clone, Debug, PartialEq)]
pub struct AiSmartRuntimeDecision {
    pub enabled: bool,
    pub mode: String,
    pub game_phase: String,
    pub anomaly_score: f64,
    pub confidence: f64,
    pub predicted_temp_10s: f64,
    pub prediction: String,
    pub learned_baseline: String,
    pub last_action: String,
    pub fan_rpm_bias: i32,
    pub prefer_performance: bool,
    pub prefer_idle: bool,
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
enum DateTimeKind {
    Unspecified,
    Utc,
    Local,
}

/// .NET `DateTime` v modelu: ticky i `Kind` musí přežít JSON roundtrip.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
struct SmartDateTime {
    value: DotNetDateTime,
    kind: DateTimeKind,
}

impl SmartDateTime {
    const MIN_VALUE: Self = Self {
        value: DotNetDateTime::MIN_VALUE,
        kind: DateTimeKind::Unspecified,
    };

    fn utc_now() -> Self {
        Self {
            value: DotNetDateTime::utc_now(),
            kind: DateTimeKind::Utc,
        }
    }

    fn from_abi(ticks: i64, kind: i32) -> Self {
        let value = DotNetDateTime::from_ticks(ticks).unwrap_or(Self::MIN_VALUE.value);
        let kind = match kind {
            0 => DateTimeKind::Unspecified,
            1 => DateTimeKind::Utc,
            2 => DateTimeKind::Local,
            _ => DateTimeKind::Unspecified,
        };
        Self { value, kind }
    }

    fn ticks(self) -> i64 {
        self.value.ticks()
    }

    const fn kind_code(self) -> i32 {
        match self.kind {
            DateTimeKind::Unspecified => 0,
            DateTimeKind::Utc => 1,
            DateTimeKind::Local => 2,
        }
    }

    fn parse(value: &str) -> Option<Self> {
        let bytes = value.as_bytes();
        if bytes.len() == 10 && bytes[4] == b'-' && bytes[7] == b'-' {
            let normalized = format!("{value}T00:00:00Z");
            return Some(Self {
                value: DotNetDateTime::parse(&normalized)?,
                kind: DateTimeKind::Unspecified,
            });
        }

        let (core, kind, offset) = split_datetime_zone(value)?;
        let core_bytes = core.as_bytes();
        if core_bytes.len() < 16
            || core_bytes.get(4) != Some(&b'-')
            || core_bytes.get(7) != Some(&b'-')
            || core_bytes.get(10) != Some(&b'T')
            || core_bytes.get(13) != Some(&b':')
        {
            return None;
        }

        // System.Text.Json přijímá minuty bez sekund, libovolný počet desetinných
        // číslic (zachovává prvních sedm) a offset tvaru ±HH i ±HH:MM.
        let normalized_core = if core_bytes.len() == 16 {
            format!("{core}:00")
        } else if core_bytes.len() == 19 {
            core.to_owned()
        } else if core_bytes.len() > 20 && core_bytes[19] == b'.' {
            let digits = &core_bytes[20..];
            if digits.is_empty() || !digits.iter().all(u8::is_ascii_digit) {
                return None;
            }
            let retained = core.get(20..usize::min(core.len(), 27))?;
            let fraction = retained
                .parse::<u32>()
                .ok()?
                .checked_mul(10_u32.pow(7 - retained.len() as u32))?;
            format!("{}.{fraction:07}", &core[..19])
        } else {
            return None;
        };
        let normalized = format!("{normalized_core}{offset}");
        let parsed = DotNetDateTime::parse(&normalized)?;
        Some(Self {
            value: match kind {
                DateTimeKind::Unspecified | DateTimeKind::Utc => parsed,
                DateTimeKind::Local => DotNetDateTime::from_ticks(utc_to_local(parsed.ticks())?)?,
            },
            kind,
        })
    }

    fn to_roundtrip(self) -> Option<String> {
        let calendar = self.value.to_roundtrip();
        let mut local = calendar
            .strip_suffix('Z')
            .expect("DotNetDateTime roundtrip always ends with Z")
            .to_owned();
        // System.Text.Json oproti DateTime.ToString("O") odstraní koncové nuly
        // frakce a při celé sekundě vypustí i desetinnou tečku.
        if let Some(decimal) = local.rfind('.') {
            let fraction = &local[decimal + 1..];
            let significant = fraction.trim_end_matches('0');
            if significant.is_empty() {
                local.truncate(decimal);
            } else {
                local.truncate(decimal + 1 + significant.len());
            }
        }
        match self.kind {
            DateTimeKind::Unspecified => Some(local),
            DateTimeKind::Utc => Some(format!("{local}Z")),
            DateTimeKind::Local => {
                let utc_ticks = local_to_utc(self.ticks())?;
                let offset = (self.ticks() - utc_ticks) / TICKS_PER_SECOND;
                let sign = if offset < 0 { '-' } else { '+' };
                let absolute = offset.unsigned_abs();
                Some(format!(
                    "{local}{sign}{:02}:{:02}",
                    absolute / 3600,
                    absolute % 3600 / 60
                ))
            }
        }
    }
}

fn split_datetime_zone(value: &str) -> Option<(&str, DateTimeKind, String)> {
    let bytes = value.as_bytes();
    if bytes.last() == Some(&b'Z') {
        return Some((
            value.get(..value.len() - 1)?,
            DateTimeKind::Utc,
            "Z".to_owned(),
        ));
    }

    let offset_position =
        if bytes.len() >= 3 && matches!(bytes.get(bytes.len() - 3), Some(b'+' | b'-')) {
            bytes.len() - 3
        } else if bytes.len() >= 6 && matches!(bytes.get(bytes.len() - 6), Some(b'+' | b'-')) {
            bytes.len() - 6
        } else {
            return Some((value, DateTimeKind::Unspecified, "Z".to_owned()));
        };
    let suffix = value.get(offset_position..)?;
    if suffix.len() != 3 && suffix.len() != 6 {
        return None;
    }
    let suffix_bytes = suffix.as_bytes();
    if !suffix_bytes[1..3].iter().all(u8::is_ascii_digit) {
        return None;
    }
    let hours = suffix.get(1..3)?.parse::<u32>().ok()?;
    let minutes = if suffix.len() == 3 {
        0
    } else {
        if suffix_bytes[3] != b':' || !suffix_bytes[4..6].iter().all(u8::is_ascii_digit) {
            return None;
        }
        suffix.get(4..6)?.parse::<u32>().ok()?
    };
    if hours > 14 || minutes > 59 || hours * 60 + minutes > 14 * 60 {
        return None;
    }
    let normalized = if suffix.len() == 3 {
        format!("{suffix}:00")
    } else {
        suffix.to_owned()
    };
    Some((
        value.get(..offset_position)?,
        DateTimeKind::Local,
        normalized,
    ))
}

impl Serialize for SmartDateTime {
    fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        let value = self
            .to_roundtrip()
            .ok_or_else(|| serde::ser::Error::custom("invalid local .NET DateTime"))?;
        serializer.serialize_str(&value)
    }
}

impl<'de> Deserialize<'de> for SmartDateTime {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        let value = String::deserialize(deserializer)?;
        Self::parse(&value).ok_or_else(|| de::Error::custom("invalid .NET DateTime"))
    }
}

impl Default for SmartDateTime {
    fn default() -> Self {
        Self::MIN_VALUE
    }
}

fn to_filetime(ticks: i64) -> Option<FILETIME> {
    let windows_ticks = u64::try_from(ticks.checked_sub(TICKS_AT_UNIX_EPOCH)?).ok()?;
    Some(FILETIME {
        dwLowDateTime: windows_ticks as u32,
        dwHighDateTime: (windows_ticks >> 32) as u32,
    })
}

fn from_filetime(value: FILETIME) -> Option<DotNetDateTime> {
    let windows_ticks = (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime);
    let ticks = i64::try_from(windows_ticks.checked_add(TICKS_AT_UNIX_EPOCH as u64)?).ok()?;
    DotNetDateTime::from_ticks(ticks)
}

fn utc_to_local(ticks: i64) -> Option<i64> {
    let utc = to_filetime(ticks)?;
    let mut local = FILETIME::default();
    // SAFETY: Oba ukazatele směřují na platné FILETIME struktury žijící po celé volání.
    unsafe { FileTimeToLocalFileTime(&utc, &mut local) }.ok()?;
    from_filetime(local).map(|value| value.ticks())
}

fn local_to_utc(ticks: i64) -> Option<i64> {
    let local = to_filetime(ticks)?;
    let mut utc = FILETIME::default();
    // SAFETY: Oba ukazatele směřují na platné FILETIME struktury žijící po celé volání.
    unsafe { LocalFileTimeToFileTime(&local, &mut utc) }.ok()?;
    from_filetime(utc).map(|value| value.ticks())
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "PascalCase")]
struct AiSmartWorkloadBaseline {
    samples: i32,
    avg_temp_c: f64,
    avg_power_w: f64,
    avg_load_percent: f64,
    avg_rpm: f64,
    // Hand-written Deserialize čte „AvgClockMHz", odvozený Serialize
    // bez tohoto přejmenování psal „AvgClockMhz".
    #[serde(rename = "AvgClockMHz")]
    avg_clock_mhz: f64,
    updated_utc: SmartDateTime,
}

impl<'de> Deserialize<'de> for AiSmartWorkloadBaseline {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        struct BaselineVisitor;

        impl<'de> Visitor<'de> for BaselineVisitor {
            type Value = AiSmartWorkloadBaseline;

            fn expecting(&self, formatter: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
                formatter.write_str("an AI Smart workload baseline")
            }

            fn visit_map<M: MapAccess<'de>>(self, mut map: M) -> Result<Self::Value, M::Error> {
                let mut samples = None;
                let mut temp = None;
                let mut power = None;
                let mut load = None;
                let mut rpm = None;
                let mut clock = None;
                let mut updated_utc = None;
                while let Some(key) = map.next_key::<String>()? {
                    match key.as_str() {
                        "Samples" => samples = Some(map.next_value()?),
                        "AvgTempC" => temp = Some(map.next_value()?),
                        "AvgPowerW" => power = Some(map.next_value()?),
                        "AvgLoadPercent" => load = Some(map.next_value()?),
                        "AvgRpm" => rpm = Some(map.next_value()?),
                        "AvgClockMHz" => clock = Some(map.next_value()?),
                        "UpdatedUtc" => updated_utc = Some(map.next_value()?),
                        _ => {
                            let _: de::IgnoredAny = map.next_value()?;
                        }
                    }
                }
                Ok(AiSmartWorkloadBaseline {
                    samples: samples.unwrap_or_default(),
                    avg_temp_c: temp.unwrap_or_default(),
                    avg_power_w: power.unwrap_or_default(),
                    avg_load_percent: load.unwrap_or_default(),
                    avg_rpm: rpm.unwrap_or_default(),
                    avg_clock_mhz: clock.unwrap_or_default(),
                    updated_utc: updated_utc.unwrap_or_default(),
                })
            }
        }

        deserializer.deserialize_map(BaselineVisitor)
    }
}

impl AiSmartWorkloadBaseline {
    fn to_abi(self) -> SmartBaseline {
        SmartBaseline {
            temp: self.avg_temp_c,
            power: self.avg_power_w,
            load: self.avg_load_percent,
            rpm: self.avg_rpm,
            clock: self.avg_clock_mhz,
            updated: self.updated_utc.ticks(),
            samples: self.samples,
            reserved: 0,
        }
    }

    fn from_abi(value: SmartBaseline, updated_utc: SmartDateTime) -> Self {
        Self {
            samples: value.samples,
            avg_temp_c: value.temp,
            avg_power_w: value.power,
            avg_load_percent: value.load,
            avg_rpm: value.rpm,
            avg_clock_mhz: value.clock,
            updated_utc,
        }
    }
}

/// Udržuje pořadí klíčů jako C# `Dictionary` a kanonické názvy po sanitizaci.
#[derive(Clone, Debug, Default, PartialEq)]
struct WorkloadBaselines(Vec<(String, AiSmartWorkloadBaseline)>);

impl WorkloadBaselines {
    fn get(&self, workload: AiWorkloadClass) -> Option<&AiSmartWorkloadBaseline> {
        let key = workload.key();
        self.0
            .iter()
            .find(|(stored, _)| stored.eq_ignore_ascii_case(key))
            .map(|(_, baseline)| baseline)
    }

    fn insert(&mut self, key: String, baseline: AiSmartWorkloadBaseline) {
        if let Some((stored, current)) = self
            .0
            .iter_mut()
            .find(|(stored, _)| stored.eq_ignore_ascii_case(&key))
        {
            *stored = key;
            *current = baseline;
        } else {
            self.0.push((key, baseline));
        }
    }

    fn is_empty(&self) -> bool {
        self.0.is_empty()
    }
}

impl Serialize for WorkloadBaselines {
    fn serialize<S: Serializer>(&self, serializer: S) -> Result<S::Ok, S::Error> {
        let mut map = serializer.serialize_map(Some(self.0.len()))?;
        for (key, baseline) in &self.0 {
            map.serialize_entry(key, baseline)?;
        }
        map.end()
    }
}

impl<'de> Deserialize<'de> for WorkloadBaselines {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        struct WorkloadVisitor;

        impl<'de> Visitor<'de> for WorkloadVisitor {
            type Value = WorkloadBaselines;

            fn expecting(&self, formatter: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
                formatter.write_str("a map of AI Smart workload baselines")
            }

            fn visit_map<M: MapAccess<'de>>(self, mut map: M) -> Result<Self::Value, M::Error> {
                let mut entries: Vec<(String, Option<AiSmartWorkloadBaseline>)> = Vec::new();
                while let Some(entry) =
                    map.next_entry::<String, Option<AiSmartWorkloadBaseline>>()?
                {
                    // System.Text.Json u přesně stejného klíče ponechá poslední hodnotu;
                    // varianty podle velikosti písmen zůstanou oddělené až do sanitizace.
                    if let Some((_, current)) =
                        entries.iter_mut().find(|stored| stored.0 == entry.0)
                    {
                        *current = entry.1;
                    } else {
                        entries.push(entry);
                    }
                }
                Ok(WorkloadBaselines(
                    entries
                        .into_iter()
                        .filter_map(|(key, value)| value.map(|value| (key, value)))
                        .collect(),
                ))
            }
        }

        deserializer.deserialize_map(WorkloadVisitor)
    }
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "PascalCase")]
struct AiSmartRuntimeModel {
    samples: i32,
    avg_temp_c: f64,
    avg_power_w: f64,
    avg_load_percent: f64,
    avg_rpm: f64,
    // Hand-written Deserialize čte „AvgClockMHz", odvozený Serialize
    // bez tohoto přejmenování psal „AvgClockMhz".
    #[serde(rename = "AvgClockMHz")]
    avg_clock_mhz: f64,
    updated_utc: SmartDateTime,
    workloads: Option<WorkloadBaselines>,
}

impl<'de> Deserialize<'de> for AiSmartRuntimeModel {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        struct ModelVisitor;

        impl<'de> Visitor<'de> for ModelVisitor {
            type Value = AiSmartRuntimeModel;

            fn expecting(&self, formatter: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
                formatter.write_str("an AI Smart runtime model")
            }

            fn visit_map<M: MapAccess<'de>>(self, mut map: M) -> Result<Self::Value, M::Error> {
                let mut samples = None;
                let mut temp = None;
                let mut power = None;
                let mut load = None;
                let mut rpm = None;
                let mut clock = None;
                let mut updated_utc = None;
                let mut workloads = None;
                while let Some(key) = map.next_key::<String>()? {
                    match key.as_str() {
                        "Samples" => samples = Some(map.next_value()?),
                        "AvgTempC" => temp = Some(map.next_value()?),
                        "AvgPowerW" => power = Some(map.next_value()?),
                        "AvgLoadPercent" => load = Some(map.next_value()?),
                        "AvgRpm" => rpm = Some(map.next_value()?),
                        "AvgClockMHz" => clock = Some(map.next_value()?),
                        "UpdatedUtc" => updated_utc = Some(map.next_value()?),
                        "Workloads" => workloads = map.next_value()?,
                        _ => {
                            let _: de::IgnoredAny = map.next_value()?;
                        }
                    }
                }
                Ok(AiSmartRuntimeModel {
                    samples: samples.unwrap_or_default(),
                    avg_temp_c: temp.unwrap_or_default(),
                    avg_power_w: power.unwrap_or_default(),
                    avg_load_percent: load.unwrap_or_default(),
                    avg_rpm: rpm.unwrap_or_default(),
                    avg_clock_mhz: clock.unwrap_or_default(),
                    updated_utc: updated_utc.unwrap_or_default(),
                    workloads,
                })
            }
        }

        deserializer.deserialize_map(ModelVisitor)
    }
}

impl Default for AiSmartRuntimeModel {
    fn default() -> Self {
        Self {
            samples: 0,
            avg_temp_c: 55.0,
            avg_power_w: 55.0,
            avg_load_percent: 20.0,
            avg_rpm: 1620.0,
            avg_clock_mhz: 2800.0,
            updated_utc: SmartDateTime::MIN_VALUE,
            workloads: None,
        }
    }
}

impl AiSmartRuntimeModel {
    fn global_baseline(&self) -> SmartBaseline {
        SmartBaseline {
            temp: self.avg_temp_c,
            power: self.avg_power_w,
            load: self.avg_load_percent,
            rpm: self.avg_rpm,
            clock: self.avg_clock_mhz,
            updated: self.updated_utc.ticks(),
            samples: self.samples,
            reserved: 0,
        }
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
struct ActionCode(i32);

impl ActionCode {
    fn from_code(code: i32) -> Self {
        assert!(
            (0..=10).contains(&code),
            "neplatný NativeCore Smart action {code}"
        );
        Self(code)
    }

    fn text(self) -> &'static str {
        ACTION_TEXTS[self.0 as usize]
    }
}

#[derive(Clone, Debug)]
struct BaselineLabelCache {
    source: &'static str,
    baseline: SmartBaseline,
    text: String,
}

/// Synchronní vlastník AI Smart modelu; sdílený `NativeCore` zůstává mimo tick.
pub struct AiSmartRuntimeService {
    native: Arc<NativeCore>,
    model: AiSmartRuntimeModel,
    model_generation: u64,
    global_baseline_generation: Option<u64>,
    global_baseline_cache: Option<SmartBaseline>,
    baseline_label_cache: Option<BaselineLabelCache>,
    last_persist_utc: SmartDateTime,
    last_persist_failure_utc: SmartDateTime,
    last_model_sample_utc: SmartDateTime,
    last_model_sample_workload: AiWorkloadClass,
    model_dirty: bool,
    previous_temp: Option<f64>,
    previous_temp_utc: SmartDateTime,
    smoothed_trend: f64,
    smoothed_anomaly: f64,
    high_anomaly_votes: i32,
    last_anomaly_evidence_utc: SmartDateTime,
    last_confidence_workload: AiWorkloadClass,
    workload_stable_samples: i32,
    last_confidence_sample_utc: SmartDateTime,
    last_action: ActionCode,
    last_action_utc: SmartDateTime,
    last_action_log_utc: SmartDateTime,
    last_logged_action: String,
    numbers: CurrentCultureNumbers,
}

impl AiSmartRuntimeService {
    /// Načte a sanitizuje model; při nesprávném nebo nedostupném JSON použije prázdný model.
    pub fn new(native: Arc<NativeCore>) -> Self {
        let model = load_model(&native);
        Self {
            native,
            model,
            model_generation: 0,
            global_baseline_generation: None,
            global_baseline_cache: None,
            baseline_label_cache: None,
            last_persist_utc: SmartDateTime::MIN_VALUE,
            last_persist_failure_utc: SmartDateTime::MIN_VALUE,
            last_model_sample_utc: SmartDateTime::MIN_VALUE,
            last_model_sample_workload: AiWorkloadClass::Unknown,
            model_dirty: false,
            previous_temp: None,
            previous_temp_utc: SmartDateTime::MIN_VALUE,
            smoothed_trend: 0.0,
            smoothed_anomaly: 0.0,
            high_anomaly_votes: 0,
            last_anomaly_evidence_utc: SmartDateTime::MIN_VALUE,
            last_confidence_workload: AiWorkloadClass::Unknown,
            workload_stable_samples: 0,
            last_confidence_sample_utc: SmartDateTime::MIN_VALUE,
            last_action: ActionCode(0),
            last_action_utc: SmartDateTime::MIN_VALUE,
            last_action_log_utc: SmartDateTime::MIN_VALUE,
            last_logged_action: String::new(),
            numbers: CurrentCultureNumbers::new(),
        }
    }

    /// Zpracuje jednu sériovou vzorku a vrátí kompletní rozhodnutí pro FanAgent.
    #[expect(
        clippy::too_many_arguments,
        reason = "Signatura odpovídá sériovému ticku C# AiSmartRuntimeService."
    )]
    pub fn tick(
        &mut self,
        enabled: bool,
        telemetry: &CpuTelemetrySample,
        live_rpms: Option<[i32; 4]>,
        target_mode_rpm: i32,
        hid_ok: bool,
        game_active: bool,
        real_idle: bool,
        load_percent: f64,
        blocker: &str,
        workload: AiWorkloadClass,
    ) -> AiSmartRuntimeDecision {
        let now = SmartDateTime::utc_now();
        let baseline = if enabled {
            self.resolve_baseline(workload, now)
        } else {
            SmartBaseline::default()
        };
        let mut state = SmartState {
            previous_temp: self.previous_temp.unwrap_or_default(),
            previous_present: i32::from(self.previous_temp.is_some()),
            previous_ticks: self.previous_temp_utc.ticks(),
            previous_kind: self.previous_temp_utc.kind_code(),
            trend: self.smoothed_trend,
            anomaly: self.smoothed_anomaly,
            anomaly_votes: self.high_anomaly_votes,
            anomaly_ticks: self.last_anomaly_evidence_utc.ticks(),
            anomaly_kind: self.last_anomaly_evidence_utc.kind_code(),
            confidence_workload: self.last_confidence_workload as i32,
            stable_samples: self.workload_stable_samples,
            confidence_ticks: self.last_confidence_sample_utc.ticks(),
            confidence_kind: self.last_confidence_sample_utc.kind_code(),
            ..SmartState::default()
        };
        let rpm_values: &[i32] = live_rpms.as_ref().map_or(&[], |values| values.as_slice());
        let average_rpm = if enabled {
            self.native.smart_average_rpm(rpm_values)
        } else {
            0.0
        };
        let mut input = SmartInput {
            baseline,
            now: now.ticks(),
            last_model_ticks: self.last_model_sample_utc.ticks(),
            last_model_workload: self.last_model_sample_workload as i32,
            temp: telemetry.celsius.unwrap_or(f64::NAN),
            power: telemetry.package_power_w.unwrap_or(f64::NAN),
            clock: telemetry.effective_clock_mhz.unwrap_or(f64::NAN),
            load: load_percent,
            rpm: average_rpm,
            target: target_mode_rpm,
            workload: workload as i32,
            enabled: i32::from(enabled),
            hid: i32::from(hid_ok),
            game: i32::from(game_active),
            idle: i32::from(real_idle),
            ..SmartInput::default()
        };
        let Some(result) = native_or_none(
            self.native
                .smart_tick(&mut state, &mut input, Some(blocker)),
            "Smart tick",
        ) else {
            return self.degraded_decision(workload, now);
        };
        self.absorb_state(state);
        let game_phase = phase_text(result.phase);

        if !enabled {
            self.persist_model_if_due(workload, now, true);
            return AiSmartRuntimeDecision {
                enabled: false,
                mode: "OFF".to_owned(),
                game_phase: game_phase.to_owned(),
                anomaly_score: 0.0,
                confidence: 0.0,
                predicted_temp_10s: result.predicted,
                prediction: "AI Smart Runtime je vypnutý.".to_owned(),
                learned_baseline: self.baseline_text(workload, now),
                last_action: self.last_action.text().to_owned(),
                fan_rpm_bias: 0,
                prefer_performance: false,
                prefer_idle: false,
            };
        }

        if result.learn != 0 {
            self.update_model(&result, input.rpm, workload, now);
        }
        let prediction = build_prediction(&self.native, &result, game_phase, &self.numbers);
        self.maybe_set_action(
            result.anomaly,
            result.bias,
            hid_ok,
            result.temperature_available != 0,
            input.rpm,
            target_mode_rpm,
            result.phase,
            now,
        );
        self.persist_model_if_due(workload, now, false);

        AiSmartRuntimeDecision {
            enabled: true,
            mode: mode_text(result.mode).to_owned(),
            game_phase: game_phase.to_owned(),
            anomaly_score: result.rounded_anomaly,
            confidence: result.rounded_confidence,
            predicted_temp_10s: result.rounded_predicted,
            prediction,
            learned_baseline: self.baseline_text(workload, now),
            last_action: self.last_action.text().to_owned(),
            fan_rpm_bias: result.bias,
            prefer_performance: result.performance != 0,
            prefer_idle: result.idle != 0,
        }
    }

    /// Rozhodnutí pro tick, ve kterém NativeCore vrací verdikt mimo ABI: drží
    /// naposledy známý stav a navenek se chová jako vypnutá vrstva, tedy žádná
    /// změna režimu ani biasu.
    fn degraded_decision(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) -> AiSmartRuntimeDecision {
        AiSmartRuntimeDecision {
            enabled: false,
            mode: "OFF".to_owned(),
            game_phase: "None".to_owned(),
            anomaly_score: 0.0,
            confidence: 0.0,
            predicted_temp_10s: 0.0,
            prediction: "Rozhodnutí AI Smart není k dispozici.".to_owned(),
            learned_baseline: self.baseline_text(workload, now),
            last_action: self.last_action.text().to_owned(),
            fan_rpm_bias: 0,
            prefer_performance: false,
            prefer_idle: false,
        }
    }

    /// Aplikuje bias a bezpečnostní strop přes stejný NativeCore export jako C#.
    pub fn adjust_auto65_target(&self, base_rpm: i32, decision: &AiSmartRuntimeDecision) -> i32 {
        self.native.smart_adjust_target(
            base_rpm,
            decision.enabled,
            decision.fan_rpm_bias,
            decision.anomaly_score,
            MAXIMUM_RPM,
        )
    }

    fn absorb_state(&mut self, state: SmartState) {
        self.previous_temp = (state.previous_present != 0).then_some(state.previous_temp);
        self.previous_temp_utc = SmartDateTime::from_abi(state.previous_ticks, state.previous_kind);
        self.smoothed_trend = state.trend;
        self.smoothed_anomaly = state.anomaly;
        self.high_anomaly_votes = state.anomaly_votes;
        self.last_anomaly_evidence_utc =
            SmartDateTime::from_abi(state.anomaly_ticks, state.anomaly_kind);
        self.last_confidence_workload = AiWorkloadClass::from_code(state.confidence_workload);
        self.workload_stable_samples = state.stable_samples;
        self.last_confidence_sample_utc =
            SmartDateTime::from_abi(state.confidence_ticks, state.confidence_kind);
    }

    fn baseline_eligible(&self, samples: i32, updated: i64, now: SmartDateTime) -> bool {
        native_or_none(
            self.native
                .smart_baseline_eligible(samples, updated, now.ticks()),
            "Smart baseline eligibility",
        )
        .unwrap_or(false)
    }

    fn workload_baseline_fresh(
        &self,
        baseline: AiSmartWorkloadBaseline,
        now: SmartDateTime,
    ) -> bool {
        self.baseline_eligible(baseline.samples.max(20), baseline.updated_utc.ticks(), now)
    }

    fn resolve_baseline(&mut self, workload: AiWorkloadClass, now: SmartDateTime) -> SmartBaseline {
        if workload != AiWorkloadClass::Unknown {
            let specialized = self.model.workloads.as_ref().and_then(|workloads| {
                workloads.get(workload).and_then(|baseline| {
                    self.baseline_eligible(baseline.samples, baseline.updated_utc.ticks(), now)
                        .then_some(baseline.to_abi())
                })
            });
            if let Some(baseline) = specialized {
                return baseline;
            }
        }

        if self.global_baseline_generation != Some(self.model_generation) {
            self.global_baseline_cache = Some(self.model.global_baseline());
            self.global_baseline_generation = Some(self.model_generation);
        }
        self.global_baseline_cache
            .unwrap_or_else(|| self.model.global_baseline())
    }

    fn baseline_text(&mut self, workload: AiWorkloadClass, now: SmartDateTime) -> String {
        let (baseline, source) = if workload != AiWorkloadClass::Unknown {
            match self.model.workloads.as_ref().and_then(|workloads| {
                workloads.get(workload).and_then(|baseline| {
                    self.baseline_eligible(baseline.samples, baseline.updated_utc.ticks(), now)
                        .then_some(baseline.to_abi())
                })
            }) {
                Some(baseline) => (baseline, workload.key()),
                None => (self.resolve_baseline(workload, now), "global"),
            }
        } else {
            (self.resolve_baseline(workload, now), "global")
        };

        if self.baseline_label_cache.as_ref().is_some_and(|cache| {
            cache.source == source && smart_baseline_eq(cache.baseline, baseline)
        }) {
            return self
                .baseline_label_cache
                .as_ref()
                .expect("právě ověřená baseline label cache")
                .text
                .clone();
        }

        let text = format!(
            "{source} n={} • {}°C • {}W • {}% • {}RPM",
            baseline.samples,
            self.numbers.format(baseline.temp, 1),
            self.numbers.format(baseline.power, 0),
            self.numbers.format(baseline.load, 0),
            self.numbers.format(baseline.rpm, 0)
        );
        self.baseline_label_cache = Some(BaselineLabelCache {
            source,
            baseline,
            text: text.clone(),
        });
        text
    }

    fn update_model(
        &mut self,
        result: &SmartOutput,
        rpm: f64,
        workload: AiWorkloadClass,
        now: SmartDateTime,
    ) {
        let current = if workload == AiWorkloadClass::Unknown {
            None
        } else {
            self.model
                .workloads
                .as_ref()
                .and_then(|workloads| workloads.get(workload))
                .copied()
        };
        let current_present =
            current.is_some_and(|baseline| self.workload_baseline_fresh(baseline, now));
        let mut global = self.model.global_baseline();
        let mut learned =
            current.map_or_else(SmartBaseline::default, AiSmartWorkloadBaseline::to_abi);
        let sample = SmartBaseline {
            temp: result.temp,
            power: result.power,
            load: result.load,
            rpm,
            clock: result.clock,
            updated: now.ticks(),
            samples: 0,
            reserved: 0,
        };
        self.native
            .smart_model_update(&mut global, &mut learned, current_present, sample);

        self.model.samples = global.samples;
        self.model.avg_temp_c = global.temp;
        self.model.avg_power_w = global.power;
        self.model.avg_load_percent = global.load;
        self.model.avg_rpm = global.rpm;
        self.model.avg_clock_mhz = global.clock;
        self.model.updated_utc = now;
        self.last_model_sample_utc = now;
        self.last_model_sample_workload = workload;
        self.model_generation = self.model_generation.wrapping_add(1);
        self.model_dirty = true;

        if workload == AiWorkloadClass::Unknown {
            return;
        }
        let baseline = AiSmartWorkloadBaseline::from_abi(learned, now);
        self.model
            .workloads
            .get_or_insert_with(WorkloadBaselines::default)
            .insert(workload.key().to_owned(), baseline);
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI rozhodnutí SmartAction."
    )]
    fn maybe_set_action(
        &mut self,
        anomaly: f64,
        fan_bias: i32,
        hid_ok: bool,
        temperature_available: bool,
        avg_rpm: f64,
        target_rpm: i32,
        game_phase: i32,
        now: SmartDateTime,
    ) {
        let Some(Some(code)) = native_or_none(
            self.native.smart_action(
                anomaly,
                fan_bias,
                hid_ok,
                temperature_available,
                avg_rpm,
                target_rpm,
                game_phase,
                self.last_action.0,
                self.last_action_utc.ticks(),
                now.ticks(),
            ),
            "Smart action",
        ) else {
            return;
        };
        let action = ActionCode::from_code(code);
        self.last_action = action;
        self.last_action_utc = now;

        if native_or_none(
            self.native.smart_log_due(
                Some(action.text()),
                Some(&self.last_logged_action),
                self.last_action_log_utc.ticks(),
                now.ticks(),
            ),
            "Smart log cadence",
        )
        .unwrap_or(false)
        {
            self.last_logged_action = action.text().to_owned();
            self.last_action_log_utc = now;
            logging::info(
                "hardware",
                format!(
                    "AI_SMART action={} anomaly={} bias={}",
                    action.text(),
                    self.numbers.format(anomaly, 1),
                    self.numbers.format(f64::from(fan_bias), 0)
                ),
            );
        }
    }

    fn persist_model_if_due(
        &mut self,
        workload: AiWorkloadClass,
        now: SmartDateTime,
        force_due: bool,
    ) {
        if !native_or_none(
            self.native.smart_persist_due(
                self.model_dirty,
                self.last_persist_failure_utc.ticks(),
                self.last_persist_utc.ticks(),
                workload as i32,
                now.ticks(),
                force_due,
            ),
            "Smart persist cadence",
        )
        .unwrap_or(false)
        {
            return;
        }

        let result = (|| -> io::Result<()> {
            let sanitized = sanitize_model(&self.native, self.model.clone(), now)?;
            self.model = sanitized;
            self.model_generation = self.model_generation.wrapping_add(1);
            let json = serde_json::to_string(&self.model).map_err(io::Error::other)?;
            write_text_atomic(&paths::ai_smart_model_path(), &json)
        })();
        match result {
            Ok(()) => {
                self.last_persist_utc = now;
                self.last_persist_failure_utc = SmartDateTime::MIN_VALUE;
                self.model_dirty = false;
            }
            Err(error) => {
                self.last_persist_failure_utc = now;
                logging::error("hardware", "AI Smart model persist failed", Some(&error));
            }
        }
    }
}

static NATIVE_VERDICT_FAILURES: OnceLock<Mutex<HashSet<&'static str>>> = OnceLock::new();

/// Původní `require_native` panikoval, jenže po panicu se AI smyčka už nerestartuje
/// (`restart_requested` zůstane false) a úklid pak selže — jeden cizí verdikt
/// tudíž umlčí celou vrstvu. Neočekávaná hodnota proto tick jen vynechá;
/// hláší se jednou za operaci, aby trvalý version skew nezaplavil deník.
fn native_or_none<T>(result: io::Result<T>, operation: &'static str) -> Option<T> {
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

fn smart_baseline_eq(left: SmartBaseline, right: SmartBaseline) -> bool {
    fn number_eq(left: f64, right: f64) -> bool {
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

fn sanitize_model(
    native: &NativeCore,
    model: AiSmartRuntimeModel,
    now: SmartDateTime,
) -> io::Result<AiSmartRuntimeModel> {
    let mut global = model.global_baseline();
    native.smart_sanitize(&mut global, false, true, now.ticks())?;
    let updated_utc = if global.updated == model.updated_utc.ticks() {
        model.updated_utc
    } else {
        SmartDateTime::MIN_VALUE
    };
    let mut sanitized = AiSmartRuntimeModel {
        samples: global.samples,
        avg_temp_c: global.temp,
        avg_power_w: global.power,
        avg_load_percent: global.load,
        avg_rpm: global.rpm,
        avg_clock_mhz: global.clock,
        updated_utc,
        workloads: None,
    };

    if let Some(workloads) = model.workloads {
        let mut accepted = WorkloadBaselines::default();
        for (key, baseline) in workloads.0 {
            let Some(code) =
                native_or_none(native.smart_workload_key(Some(&key)), "Smart workload key")
            else {
                continue;
            };
            let workload = AiWorkloadClass::from_code(code);
            if workload == AiWorkloadClass::Unknown {
                continue;
            }
            let mut value = baseline.to_abi();
            if !native.smart_sanitize(&mut value, true, true, now.ticks())? {
                continue;
            }
            accepted.insert(
                workload.key().to_owned(),
                AiSmartWorkloadBaseline::from_abi(value, baseline.updated_utc),
            );
        }
        if !accepted.is_empty() {
            sanitized.workloads = Some(accepted);
        }
    }
    Ok(sanitized)
}

fn load_model(native: &NativeCore) -> AiSmartRuntimeModel {
    (|| -> io::Result<AiSmartRuntimeModel> {
        let writable = paths::ai_smart_model_path();
        let legacy = paths::program_data_root().join("ai-smart-model.json");
        let load_path = if writable.is_file() {
            writable
        } else if legacy.is_file() {
            legacy
        } else {
            writable
        };
        let file = File::open(load_path)?;
        let length = file.metadata()?.len();
        if length > MAX_MODEL_BYTES {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "AI Smart model exceeds the 1 MiB load limit",
            ));
        }
        let mut bytes = Vec::with_capacity(length.min(MAX_MODEL_BYTES) as usize);
        file.take(MAX_MODEL_BYTES + 1).read_to_end(&mut bytes)?;
        if bytes.len() as u64 > MAX_MODEL_BYTES {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "AI Smart model exceeds the 1 MiB load limit",
            ));
        }
        let model = serde_json::from_slice(&bytes).map_err(io::Error::other)?;
        sanitize_model(native, model, SmartDateTime::utc_now())
    })()
    .unwrap_or_else(|_| AiSmartRuntimeModel::default())
}

fn phase_text(code: i32) -> &'static str {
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

fn mode_text(code: i32) -> &'static str {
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

fn direction_text(code: i32) -> &'static str {
    match code {
        0 => "teplota je stabilní",
        1 => "teplota rychle roste",
        2 => "teplota roste",
        3 => "teplota klesá",
        _ => "teplota je stabilní",
    }
}

fn build_prediction(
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
    text.push_str(&format!(" °C • {} W • ", numbers.format(result.power, 0)));
    if result.bias > 0 {
        text.push_str(&format!(
            "předstih +{} RPM",
            numbers.format(f64::from(result.bias), 0)
        ));
    } else if result.bias < 0 {
        text.push_str(&format!(
            "zklidnění {} RPM",
            numbers.format(f64::from(result.bias), 0)
        ));
    } else {
        text.push_str("bez korekce RPM");
    }
    text.push_str(&format!(
        " • anomaly {} • confidence {}%",
        numbers.format(result.anomaly, 0),
        numbers.format(result.confidence, 0)
    ));
    if game_phase != "None" {
        text.push_str(" • ");
        text.push_str(game_phase);
    }
    text
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn model_clock_key_matches_its_own_deserializer() {
        let model = AiSmartRuntimeModel {
            samples: 4,
            avg_temp_c: 51.0,
            avg_power_w: 42.0,
            avg_load_percent: 13.0,
            avg_rpm: 900.0,
            avg_clock_mhz: 356.0,
            updated_utc: SmartDateTime::MIN_VALUE,
            workloads: None,
        };
        let text = serde_json::to_string(&model).unwrap();
        assert!(
            text.contains(r#""AvgClockMHz":356.0"#),
            "odvozený zápis musí odpovídat klíči, který čte BaselineVisitor: {text}"
        );
        let round: AiSmartRuntimeModel = serde_json::from_str(&text).unwrap();
        assert_eq!(round.avg_clock_mhz, model.avg_clock_mhz);
    }
}
