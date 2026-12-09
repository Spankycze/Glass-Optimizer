use std::io;

use super::{verdict, wide, NativeCore};

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartBaseline {
    pub temp: f64,
    pub power: f64,
    pub load: f64,
    pub rpm: f64,
    pub clock: f64,
    pub updated: i64,
    pub samples: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartState {
    pub previous_temp: f64,
    pub trend: f64,
    pub anomaly: f64,
    pub previous_ticks: i64,
    pub anomaly_ticks: i64,
    pub confidence_ticks: i64,
    pub previous_present: i32,
    pub anomaly_votes: i32,
    pub confidence_workload: i32,
    pub stable_samples: i32,
    pub previous_kind: i32,
    pub anomaly_kind: i32,
    pub confidence_kind: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartInput {
    pub baseline: SmartBaseline,
    pub now: i64,
    pub last_model_ticks: i64,
    pub temp: f64,
    pub power: f64,
    pub clock: f64,
    pub load: f64,
    pub rpm: f64,
    pub target: i32,
    pub workload: i32,
    pub last_model_workload: i32,
    pub enabled: i32,
    pub hid: i32,
    pub game: i32,
    pub idle: i32,
    pub reserved: i32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct SmartOutput {
    pub temp: f64,
    pub power: f64,
    pub clock: f64,
    pub load: f64,
    pub trend: f64,
    pub anomaly: f64,
    pub confidence: f64,
    pub predicted: f64,
    pub rounded_anomaly: f64,
    pub rounded_confidence: f64,
    pub rounded_predicted: f64,
    pub temperature_available: i32,
    pub phase: i32,
    pub mode: i32,
    pub bias: i32,
    pub performance: i32,
    pub idle: i32,
    pub learn: i32,
    pub reserved: i32,
}

// x64 SequentialLayout z RustNativeCore.SmartRuntime.cs; porušení zamítne loader.
const _: () = assert!(std::mem::size_of::<SmartBaseline>() == 56);
const _: () = assert!(std::mem::size_of::<SmartState>() == 80);
const _: () = assert!(std::mem::size_of::<SmartInput>() == 144);
const _: () = assert!(std::mem::size_of::<SmartOutput>() == 120);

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
}

fn text_argument(text: Option<&Vec<u16>>) -> (*const u16, i32) {
    text.map_or((std::ptr::null(), 0), |text| {
        (text.as_ptr(), (text.len() - 1) as i32)
    })
}
