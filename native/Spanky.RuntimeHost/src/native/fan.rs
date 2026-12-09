//! Fan exports: curve interpolation, temperature targets and the AI fan bias,
//! target and average decisions.

use std::io;

use super::{wide, NativeCore};

impl NativeCore {
    pub fn fan_curve_interpolate(&self, temperature: f64, points: [i32; 8], fallback: i32) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe {
            (self.fan_curve)(
                temperature,
                points[0],
                points[1],
                points[2],
                points[3],
                points[4],
                points[5],
                points[6],
                points[7],
                fallback,
            )
        }
    }

    pub fn fan_target_temperature_rpm(
        &self,
        current_rpm: i32,
        temperature: f64,
        target_c: i32,
        trend: f64,
    ) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe { (self.fan_target)(current_rpm, temperature, target_c, trend) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI exportu ai_fan_bias."
    )]
    pub fn ai_fan_bias(
        &self,
        temperature: f64,
        predicted: f64,
        power: f64,
        load: f64,
        trend: f64,
        anomaly: f64,
        phase: &str,
        confidence: f64,
        workload: i32,
    ) -> i32 {
        let phase = wide(phase);
        // SAFETY: UTF-16 buffer žije po celé volání a délka je v UTF-16 jednotkách.
        unsafe {
            (self.ai_fan_bias)(
                temperature,
                predicted,
                power,
                load,
                trend,
                anomaly,
                phase.as_ptr(),
                phase.len() as u32,
                confidence,
                workload,
            )
        }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají ABI exportu ai_fan_target."
    )]
    pub fn ai_fan_target(
        &self,
        current_rpm: i32,
        requested_rpm: i32,
        temperature: f64,
        predicted: f64,
        anomaly: f64,
        confidence: f64,
        workload: i32,
    ) -> i32 {
        // SAFETY: Export přebírá jen hodnoty a nemá ukazatele.
        unsafe {
            (self.ai_fan_target)(
                current_rpm,
                requested_rpm,
                temperature,
                predicted,
                anomaly,
                confidence,
                workload,
            )
        }
    }

    pub fn ai_fan_average_active(&self, rpms: &[i32]) -> io::Result<f64> {
        let mut average = 0_f64;
        // SAFETY: Slice žije po celé volání a výstupní ukazatel je platný.
        let result =
            unsafe { (self.ai_fan_average)(rpms.as_ptr(), rpms.len() as u32, &mut average) };
        if result == 1 {
            Ok(average)
        } else {
            Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "NativeCore rejected active fan RPM evidence",
            ))
        }
    }
}
