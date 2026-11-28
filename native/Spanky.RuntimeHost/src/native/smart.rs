use std::io;

use super::{
    verdict, wide, CpuTelemetryReducer, CpuTelemetrySnapshot, NativeCore, RawCpuTelemetrySnapshot,
    SmartBaseline, SmartInput, SmartOutput, SmartState,
};

impl NativeCore {
    pub fn smart_tick(
        &self,
        state: &mut SmartState,
        input: &mut SmartInput,
        blocker: Option<&str>,
    ) -> io::Result<SmartOutput> {
        let blocker = blocker.map(wide);
        let (pointer, length) = text_argument(blocker.as_ref());
        let mut output = SmartOutput::default();
        // SAFETY: Struktury mají stabilní C layout, text žije po volání a délka je v UTF-16.
        let result = unsafe {
            (self.smart_tick)(
                state,
                input,
                &mut output,
                std::mem::size_of::<SmartState>() as u32,
                std::mem::size_of::<SmartInput>() as u32,
                std::mem::size_of::<SmartOutput>() as u32,
                pointer,
                length,
            )
        };
        if result != 0 {
            return Err(io::Error::new(
                io::ErrorKind::Unsupported,
                "NativeCore Smart runtime ABI unavailable; no fan advisory issued.",
            ));
        }
        Ok(output)
    }

    pub fn smart_adjust_target(
        &self,
        base_rpm: i32,
        enabled: bool,
        bias: i32,
        anomaly: f64,
        maximum: i32,
    ) -> i32 {
        // SAFETY: Export přebírá pouze hodnoty.
        unsafe { (self.smart_adjust_target)(base_rpm, i32::from(enabled), bias, anomaly, maximum) }
    }

    pub fn smart_confidence_telemetry(
        &self,
        sample: f64,
        hid: bool,
        temperature: bool,
        power: bool,
        fresh: bool,
    ) -> f64 {
        // SAFETY: Export přebírá pouze hodnoty.
        unsafe {
            (self.smart_confidence_telemetry)(
                sample,
                i32::from(hid),
                i32::from(temperature),
                i32::from(power),
                i32::from(fresh),
            )
        }
    }

    pub fn smart_confidence_stability(&self, value: f64, workload: i32, samples: i32) -> f64 {
        // SAFETY: Export přebírá pouze hodnoty.
        unsafe { (self.smart_confidence_stability)(value, workload, samples) }
    }

    pub fn smart_trend(&self, delta: f64, seconds: f64) -> f64 {
        // SAFETY: Export přebírá pouze hodnoty.
        unsafe { (self.smart_trend)(delta, seconds) }
    }

    pub fn smart_direction(&self, trend: f64) -> io::Result<i32> {
        // SAFETY: Export přebírá pouze hodnoty.
        let result = unsafe { (self.smart_direction)(trend) };
        if (0..=3).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!("NativeCore Smart direction returned invalid code {result}"),
            ))
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI exportu smart_action."
    )]
    pub fn smart_action(
        &self,
        anomaly: f64,
        bias: i32,
        hid: bool,
        temperature: bool,
        rpm: f64,
        target: i32,
        phase: i32,
        last: i32,
        last_ticks: i64,
        now: i64,
    ) -> io::Result<Option<i32>> {
        // SAFETY: Export přebírá pouze hodnoty.
        let result = unsafe {
            (self.smart_action)(
                anomaly,
                bias,
                i32::from(hid),
                i32::from(temperature),
                rpm,
                target,
                phase,
                last,
                last_ticks,
                now,
            )
        };
        match result {
            0 => Ok(None),
            1..=10 => Ok(Some(result)),
            _ => Err(io::Error::new(
                io::ErrorKind::InvalidData,
                format!("NativeCore Smart action returned invalid code {result}"),
            )),
        }
    }

    pub fn smart_log_due(
        &self,
        action: Option<&str>,
        last: Option<&str>,
        last_ticks: i64,
        now: i64,
    ) -> io::Result<bool> {
        let action = action.map(wide);
        let last = last.map(wide);
        let (action_ptr, action_len) = text_argument(action.as_ref());
        let (last_ptr, last_len) = text_argument(last.as_ref());
        // SAFETY: Oba texty žijí po volání a délky jsou v UTF-16.
        verdict(unsafe {
            (self.smart_log_due)(action_ptr, action_len, last_ptr, last_len, last_ticks, now)
        })
    }

    pub fn smart_baseline_eligible(
        &self,
        samples: i32,
        updated: i64,
        now: i64,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá pouze hodnoty.
        verdict(unsafe { (self.smart_baseline_eligible)(samples, updated, now) })
    }

    pub fn smart_learn(
        &self,
        current: Option<SmartBaseline>,
        sample: SmartBaseline,
    ) -> SmartBaseline {
        let present = current.is_some();
        let mut current = current.unwrap_or_default();
        let mut result = SmartBaseline::default();
        // SAFETY: Všechny tři struktury jsou platné, zarovnané a mají stabilní C layout.
        unsafe { (self.smart_learn)(&mut current, i32::from(present), &sample, &mut result) };
        result
    }

    pub fn smart_model_update(
        &self,
        global: &mut SmartBaseline,
        workload: &mut SmartBaseline,
        workload_present: bool,
        sample: SmartBaseline,
    ) {
        // SAFETY: Ukazatele směřují na platné zarovnané struktury po celé volání.
        unsafe {
            (self.smart_model_update)(global, workload, i32::from(workload_present), &sample)
        };
    }

    pub fn smart_sanitize(
        &self,
        baseline: &mut SmartBaseline,
        workload: bool,
        present: bool,
        now: i64,
    ) -> io::Result<bool> {
        // SAFETY: Ukazatel směřuje na platnou zarovnanou strukturu po celé volání.
        let result = unsafe {
            (self.smart_sanitize)(baseline, i32::from(workload), i32::from(present), now)
        };
        match result {
            -3 => Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "The added or subtracted value results in an un-representable DateTime.",
            )),
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore Smart model validation failed.",
            )),
        }
    }

    pub fn smart_workload_key(&self, key: Option<&str>) -> io::Result<i32> {
        let key = key.map(wide);
        let (pointer, length) = text_argument(key.as_ref());
        // SAFETY: Text žije po volání a délka je v UTF-16.
        Ok(unsafe { (self.smart_workload_key)(pointer, length) })
    }

    pub fn smart_average_rpm(&self, values: &[i32]) -> f64 {
        // SAFETY: Slice žije po celé volání; prázdný slice má platný dangling pointer.
        unsafe { (self.smart_average_rpm)(values.as_ptr(), values.len() as i32) }
    }

    pub fn smart_blocker(&self, blocker: Option<&str>) -> io::Result<Option<f64>> {
        let blocker = blocker.map(wide);
        let (pointer, length) = text_argument(blocker.as_ref());
        let mut value = 0_f64;
        // SAFETY: Text žije po volání a výstupní ukazatel je platný.
        let result = unsafe { (self.smart_blocker)(pointer, length, &mut value) };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore Smart blocker returned invalid code",
            )),
        }
    }

    pub fn smart_persist_due(
        &self,
        dirty: bool,
        failure: i64,
        last: i64,
        workload: i32,
        now: i64,
        force: bool,
    ) -> io::Result<bool> {
        // SAFETY: Export přebírá pouze hodnoty.
        verdict(unsafe {
            (self.smart_persist_due)(
                i32::from(dirty),
                failure,
                last,
                workload,
                now,
                i32::from(force),
            )
        })
    }

    pub fn create_cpu_telemetry_reducer(&self) -> io::Result<CpuTelemetryReducer> {
        // SAFETY: Export vrací handle, který musí být uvolněn stejným modulem.
        let handle = unsafe { (self.cpu_telemetry_create)() };
        if handle == 0 {
            return Err(io::Error::other(
                "NativeCore CPU telemetry reducer allocation failed",
            ));
        }
        Ok(CpuTelemetryReducer {
            handle,
            destroy: self.cpu_telemetry_destroy,
        })
    }

    pub fn add_cpu_telemetry(
        &self,
        reducer: &CpuTelemetryReducer,
        kind: u32,
        value: f32,
        flags: u32,
        hardware: &str,
        sensor: &str,
    ) -> io::Result<()> {
        if kind > 3
            || flags > 15
            || hardware.encode_utf16().count() > 32_768
            || sensor.encode_utf16().count() > 32_768
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidInput,
                "CPU telemetry sample exceeds NativeCore limits",
            ));
        }
        let hardware = wide(hardware);
        let sensor = wide(sensor);
        // SAFETY: Handle vlastní reducer a oba texty žijí po celé volání.
        let result = unsafe {
            (self.cpu_telemetry_add)(
                reducer.handle,
                kind,
                value,
                flags,
                hardware.as_ptr(),
                (hardware.len() - 1) as u32,
                sensor.as_ptr(),
                (sensor.len() - 1) as u32,
            )
        };
        if result == 1 {
            Ok(())
        } else {
            Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore rejected CPU telemetry sample",
            ))
        }
    }

    pub fn build_cpu_telemetry(
        &self,
        reducer: &CpuTelemetryReducer,
    ) -> io::Result<CpuTelemetrySnapshot> {
        let mut raw = RawCpuTelemetrySnapshot {
            celsius: 0.0,
            load_percent: 0.0,
            effective_clock_mhz: f64::NAN,
            package_power_w: 0.0,
            motherboard_temp_c: 0.0,
            has_temperature: 0,
            has_load: 0,
            has_power: 0,
            has_board: 0,
            temperature_sensor: std::ptr::null(),
            temperature_sensor_len: 0,
            cpu_name: std::ptr::null(),
            cpu_name_len: 0,
            motherboard_sensor: std::ptr::null(),
            motherboard_sensor_len: 0,
        };
        // SAFETY: Handle vlastní reducer a raw je platná výstupní struktura.
        let result = unsafe { (self.cpu_telemetry_build)(reducer.handle, &mut raw) };
        if result != 1 {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore CPU telemetry snapshot is unavailable",
            ));
        }
        if raw.has_temperature > 1
            || raw.has_load > 1
            || raw.has_power > 1
            || raw.has_board > 1
            || !valid_optional(raw.celsius, raw.has_temperature)
            || !valid_optional(raw.load_percent, raw.has_load)
            || !valid_optional(raw.package_power_w, raw.has_power)
            || !valid_optional(raw.motherboard_temp_c, raw.has_board)
            || (raw.has_board == 0
                && (!raw.motherboard_sensor.is_null() || raw.motherboard_sensor_len != 0))
            || (!raw.effective_clock_mhz.is_nan() && !raw.effective_clock_mhz.is_finite())
        {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore CPU telemetry snapshot failed validation",
            ));
        }
        let temperature_sensor =
            read_wide(raw.temperature_sensor, raw.temperature_sensor_len, false)?;
        let cpu_name = read_wide(raw.cpu_name, raw.cpu_name_len, false)?;
        let motherboard_sensor = if raw.has_board == 1 {
            Some(read_wide(
                raw.motherboard_sensor,
                raw.motherboard_sensor_len,
                false,
            )?)
        } else {
            None
        };
        Ok(CpuTelemetrySnapshot {
            celsius: (raw.has_temperature == 1).then_some(raw.celsius),
            load_percent: (raw.has_load == 1).then_some(raw.load_percent),
            effective_clock_mhz: (!raw.effective_clock_mhz.is_nan())
                .then_some(raw.effective_clock_mhz),
            package_power_w: (raw.has_power == 1).then_some(raw.package_power_w),
            motherboard_temp_c: (raw.has_board == 1).then_some(raw.motherboard_temp_c),
            temperature_sensor,
            cpu_name,
            motherboard_sensor,
        })
    }
}

fn text_argument(text: Option<&Vec<u16>>) -> (*const u16, i32) {
    text.map_or((std::ptr::null(), 0), |text| {
        (text.as_ptr(), (text.len() - 1) as i32)
    })
}

fn valid_optional(value: f64, present: u32) -> bool {
    if present == 1 {
        value.is_finite()
    } else {
        value.is_nan()
    }
}

fn read_wide(pointer: *const u16, length: u32, allow_null: bool) -> io::Result<String> {
    if length > 32_768 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore telemetry text exceeds the limit",
        ));
    }
    if length == 0 {
        if pointer.is_null() && !allow_null {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore telemetry text pointer is missing",
            ));
        }
        return Ok(String::new());
    }
    if pointer.is_null() {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore telemetry text pointer is missing",
        ));
    }
    // SAFETY: NativeCore garantuje platný UTF-16 buffer této délky až do další build/destroy.
    let units = unsafe { std::slice::from_raw_parts(pointer, length as usize) };
    String::from_utf16(units).map_err(|_| {
        io::Error::new(
            io::ErrorKind::InvalidData,
            "NativeCore telemetry text is not valid UTF-16",
        )
    })
}
