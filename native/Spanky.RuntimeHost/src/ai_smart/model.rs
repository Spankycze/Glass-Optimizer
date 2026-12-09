use super::baseline::*;
use super::prediction::*;
use super::*;

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct AiSmartRuntimeModel {
    pub(super) samples: i32,
    pub(super) avg_temp_c: f64,
    pub(super) avg_power_w: f64,
    pub(super) avg_load_percent: f64,
    pub(super) avg_rpm: f64,
    // Hand-written Deserialize čte „AvgClockMHz", odvozený Serialize
    // bez tohoto přejmenování psal „AvgClockMhz".
    #[serde(rename = "AvgClockMHz")]
    pub(super) avg_clock_mhz: f64,
    pub(super) updated_utc: SmartDateTime,
    pub(super) workloads: Option<WorkloadBaselines>,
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
    pub(super) fn global_baseline(&self) -> SmartBaseline {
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
pub(super) struct ActionCode(pub(super) i32);

impl ActionCode {
    pub(super) fn from_code(code: i32) -> Self {
        assert!(
            (0..=10).contains(&code),
            "neplatný NativeCore Smart action {code}"
        );
        Self(code)
    }

    pub(super) fn text(self) -> &'static str {
        ACTION_TEXTS[self.0 as usize]
    }
}

pub(super) fn sanitize_model(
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

pub(super) fn load_model(native: &NativeCore) -> AiSmartRuntimeModel {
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
