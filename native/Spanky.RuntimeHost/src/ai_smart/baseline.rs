use super::*;

#[derive(Clone, Copy, Debug, Default, PartialEq, Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct AiSmartWorkloadBaseline {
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
    pub(super) fn to_abi(self) -> SmartBaseline {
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

    pub(super) fn from_abi(value: SmartBaseline, updated_utc: SmartDateTime) -> Self {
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
pub(super) struct WorkloadBaselines(pub(super) Vec<(String, AiSmartWorkloadBaseline)>);

impl WorkloadBaselines {
    pub(super) fn get(&self, workload: AiWorkloadClass) -> Option<&AiSmartWorkloadBaseline> {
        let key = workload.key();
        self.0
            .iter()
            .find(|(stored, _)| stored.eq_ignore_ascii_case(key))
            .map(|(_, baseline)| baseline)
    }

    pub(super) fn insert(&mut self, key: String, baseline: AiSmartWorkloadBaseline) {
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

    pub(super) fn is_empty(&self) -> bool {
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

#[derive(Clone, Debug)]
pub(super) struct BaselineLabelCache {
    pub(super) source: &'static str,
    pub(super) baseline: SmartBaseline,
    pub(super) text: String,
}
