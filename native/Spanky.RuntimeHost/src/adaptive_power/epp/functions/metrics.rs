use std::io;

use super::Functions;

impl Functions {
    pub(crate) fn read_system_times(&self) -> io::Result<(u64, u64, u64)> {
        let mut idle = 0_u64;
        let mut kernel = 0_u64;
        let mut user = 0_u64;
        // SAFETY: Všechny tři výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_system_times)(&mut idle, &mut kernel, &mut user) };
        if result == 1 {
            Ok((idle, kernel, user))
        } else {
            Err(io::Error::other("NativeCore nečetl systémové CPU čítače"))
        }
    }

    pub(crate) fn read_physical_memory(&self) -> io::Result<(u64, u64)> {
        let mut total = 0_u64;
        let mut available = 0_u64;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální u64.
        let result = unsafe { (self.read_physical_memory)(&mut total, &mut available) };
        if result == 1 {
            Ok((total, available))
        } else {
            Err(io::Error::other("NativeCore nečetl fyzickou paměť"))
        }
    }

    pub(crate) fn read_foreground(&self) -> io::Result<Option<(i64, i32)>> {
        let mut window = 0_isize;
        let mut process_id = 0_u32;
        // SAFETY: Oba výstupní ukazatele směřují na platné lokální hodnoty.
        let result = unsafe { (self.read_foreground)(&mut window, &mut process_id) };
        match result {
            0 => Ok(None),
            1 => {
                let pid = i32::try_from(process_id)
                    .map_err(|_| io::Error::other("Přetékající foreground PID"))?;
                Ok(Some((window as i64, pid)))
            }
            _ => Err(io::Error::other("Neplatné foreground identity")),
        }
    }

    pub(crate) fn cpu_percent(
        &self,
        warmed: bool,
        idle: u64,
        previous_idle: u64,
        total: u64,
        previous_total: u64,
    ) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.sample_cpu)(u8::from(warmed), idle, previous_idle, total, previous_total) }
    }

    pub(crate) fn process_cpu(&self, delta_ticks: i64, elapsed_ticks: i64, processors: i32) -> f64 {
        // SAFETY: Čistá numerická politika nepřebírá ukazatele.
        unsafe { (self.process_cpu)(delta_ticks, elapsed_ticks, processors) }
    }

    #[expect(
        clippy::too_many_arguments,
        reason = "Argumenty odpovídají NativeCore sample ABI."
    )]
    pub(crate) fn cpu_comparable(
        &self,
        previous_readable: bool,
        previous_ticks: i64,
        now_ticks: i64,
        previous_total: u64,
        total: u64,
        previous_idle: u64,
        idle: u64,
    ) -> io::Result<bool> {
        // SAFETY: Čistá politika přijímá pouze hodnoty a žádné ukazatele.
        let result = unsafe {
            (self.sample_cpu_comparable)(
                u8::from(previous_readable),
                previous_ticks,
                now_ticks,
                previous_total,
                total,
                previous_idle,
                idle,
            )
        };
        match result {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(io::Error::other("Neplatné CPU comparability verdikt")),
        }
    }

    pub(crate) fn used_memory_mb(&self, total: u64, available: u64) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe { (self.used_memory)(total, available, &mut value) };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné used-memory verdikt")),
        }
    }

    pub(crate) fn fresh_temperature(
        &self,
        now_ticks: i64,
        updated_ticks: i64,
        temperature: Option<f64>,
    ) -> io::Result<Option<f64>> {
        let mut value = f64::NAN;
        // SAFETY: Výstupní ukazatel směřuje na platnou lokální f64.
        let result = unsafe {
            (self.sample_temperature)(
                now_ticks,
                updated_ticks,
                u8::from(temperature.is_some()),
                temperature.unwrap_or(f64::NAN),
                &mut value,
            )
        };
        match result {
            0 => Ok(None),
            1 => Ok(Some(value)),
            _ => Err(io::Error::other("Neplatné temperature freshness verdikt")),
        }
    }
}
