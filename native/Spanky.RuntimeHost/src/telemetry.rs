#[derive(Clone, Debug, Default, PartialEq)]
pub struct CpuTelemetrySample {
    pub celsius: Option<f64>,
    pub temperature_sensor: String,
    pub cpu_name: String,
    pub load_percent: Option<f64>,
    pub effective_clock_mhz: Option<f64>,
    pub package_power_w: Option<f64>,
    pub motherboard_temp_c: Option<f64>,
    pub motherboard_sensor: Option<String>,
}

impl CpuTelemetrySample {
    pub fn unavailable() -> Self {
        Self {
            temperature_sensor: "CPU senzor nedostupný".to_string(),
            cpu_name: "CPU".to_string(),
            ..Self::default()
        }
    }
}
