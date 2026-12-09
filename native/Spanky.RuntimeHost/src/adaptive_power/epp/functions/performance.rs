use std::io;

use crate::adaptive_power_types::PerformanceSample;

use super::Functions;

impl Functions {
    pub(crate) fn sample_blocker(&self, sample: &PerformanceSample) -> io::Result<i32> {
        // SAFETY: sample je platná repr(C) struktura po celou dobu volání.
        let result = unsafe { (self.performance_sample_blocker)(sample) };
        if (0..=6).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný sample blocker"))
        }
    }

    pub(crate) fn window_blocker(&self, samples: &[PerformanceSample]) -> io::Result<i32> {
        // SAFETY: samples je platné pole PerformanceSample o délce count.
        let result =
            unsafe { (self.performance_window_blocker)(samples.as_ptr(), samples.len() as u32) };
        if result == 0 || (10..=14).contains(&result) {
            Ok(result)
        } else {
            Err(io::Error::other("Neplatný window blocker"))
        }
    }

    pub(crate) fn window_median(
        &self,
        samples: &[PerformanceSample],
        metric: u32,
    ) -> io::Result<f64> {
        let mut value = f64::NAN;
        // SAFETY: samples i výstupní median žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_window_median)(
                samples.as_ptr(),
                samples.len() as u32,
                metric,
                &mut value,
            )
        };
        if result == 1 && value.is_finite() {
            Ok(value)
        } else {
            Err(io::Error::other("Neplatný window median"))
        }
    }

    pub(crate) fn compare(
        &self,
        baseline: &[PerformanceSample],
        candidate: &[PerformanceSample],
        reference: &[PerformanceSample],
    ) -> io::Result<(i32, f64)> {
        let mut improvement = 0.0_f64;
        // SAFETY: Všechna pole a výstupní improvement žijí po celou dobu volání.
        let result = unsafe {
            (self.performance_compare)(
                baseline.as_ptr(),
                baseline.len() as u32,
                candidate.as_ptr(),
                candidate.len() as u32,
                reference.as_ptr(),
                reference.len() as u32,
                &mut improvement,
            )
        };
        let valid = result == 0 || (10..=16).contains(&result) || (21..=30).contains(&result);
        if !valid || (result == 0 && !improvement.is_finite()) {
            return Err(io::Error::other("Neplatný A/B/A compare verdikt"));
        }
        Ok((result, if result == 0 { improvement } else { 0.0 }))
    }
}
